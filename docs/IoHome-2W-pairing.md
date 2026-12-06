# IoHome two-way (2W) pairing — design and experiment plan

> **Superseded (2026-11-25): not needed.** VELUX actuators enrol over **1W**, not 2W. Eavesdropping a real PAIR button
> showed the enrolment is a `RemoveController1W` plus three no-MAC 1W key transfers, now implemented and
> hardware-verified as `IoHomeClient.PairVeluxAsync` (see [IoHome.md](IoHome.md)). The 2W research below is kept only as
> reference; no 2W firmware project is required to enrol a new controller.

Status: **research / not implemented.** This records what we know, what we have verified, and the experiments to run
before writing any 2W transmit code. Goal: let a controller we drive from the Pluto (e.g. Raspi) get itself enrolled on
a VELUX actuator, so it needs no physical remote and shares no 1W rolling counter with one.

Sources: the `iown-homecontrol` community reverse-engineering docs (Velocet/iown-homecontrol: `README`, `docs/radio.md`,
`docs/linklayer.md`, `docs/commands.md`) and `laberning/home_io_control`. None of it is an official spec or verified on
hardware. Numbers below are from those docs unless marked "measured".

## Why we are here

1W control works: we act as an existing recovered remote (house key + its address). Enrolling a *new independent* address
does not: an unknown address is rejected even with the correct house key, and the 1W key transfer (`PairAsync`, command
`0x30`) does not enrol a VELUX actuator (tried both manufacturer bytes). VELUX enrols over **2W**, which this library does
not implement. See `../../Raspi/VELUX-KEYS.md` for the hardware test log.

Before committing to 2W, the cheapest untested path is still the **1W learn-mode gesture** (actuator in learn mode, then
Down then Stop as the new identity). That needs physical access to the actuator and may make all of the below
unnecessary. 2W is the fallback.

## Ground truth from the community docs

### Channels (all three used by 2W, with frequency hopping)

| Channel | Centre | Mode |
|---|---|---|
| 1 | 868.25 MHz | 2W |
| 2 | 868.95 MHz | 1W + 2W |
| 3 | 869.85 MHz | 2W |

- FHSS dwell: **~2.7 ms per channel** (patent says 3 ms). The hop sequence/pattern is **not documented**.
- Modulation is identical to 1W: 2-FSK, 19.2 kHz deviation, 38.4 kbit/s, NRZ, UART 8N1, LSB first.

### Pairing message sequence

Two sub-exchanges; both are used when a node joins (pull, then push). "ID" = node address.

- **Pull** (device hands its key to the controller):
  `0x38 LaunchKeyTransfer` (+6-byte challenge) → `0x32 KeyTransfer` (16-byte encrypted key) →
  `0x3C ChallengeRequest` (+6) → `0x3D ChallengeResponse` (+6).
- **Push** (controller sends its stack/system key to the device):
  `0x31 AskChallenge` → `0x3C` (device's 6-byte challenge) → `0x32` (controller's encrypted key) →
  `0x3C` (device challenges back) → `0x3D` (controller responds) → `0x33 KeyTransferAck` →
  `0x36 AddressRequest` → `0x3C` → `0x3D` → `0x37 AddressAnswer` (+3-byte address).

2W frames carry **no MAC and no sequence number**; authentication is challenge/response only.

### Challenge / response and key masking

- Response = first 6 bytes of `AES-128(key, IV)`, where the IV is built from the requesting frame plus the 6-byte
  challenge — the same `constructInitialValue` as 1W, with the 6 challenge bytes in place of the 2 sequence bytes and the
  0x55 padding at offset 10.
- Worked example: AskChallenge payload `0x31`, challenge `123456789ABC` → IV `31 55555555555555 0062 123456789ABC`.
- **Verified in our code:** `IoHomeVectorTests.ConstructIv1WChecksum_MatchesTwoWayAskChallengeVector` reproduces the
  prefix `3155555555555555` and the checksum `0062`. So `IoHomeCrypto.ConstructIv1W` and the MAC already match 2W; a 2W
  response only needs an IV variant that writes the 6 challenge bytes at offset 10.
- Key masking is the scheme we already have: `AES` of a per-exchange IV under the fixed public transfer key
  `34C3466ED88F4E8E16AA473949884373`, then XOR with the key. `IoHomeCrypto.Encrypt2WKey` already implements the
  challenge-IV form. (The doc's IV layout table is garbled; trust the worked examples and `scripts/Iown-ioCrypto.py`,
  not the table.)

## Feasibility: the blocker

Reactive challenge/response means: hear the actuator's `0x3C`, compute, and transmit `0x3D` **within one FHSS dwell of
~2.7 ms**, on the right channel. Our current stack cannot come close:

- Receive is buffered: 262 144 samples ÷ 2.5 MS/s = **~105 ms per buffer**, demodulated only after the whole buffer
  arrives over TCP. Earliest we *see* a frame ≈ 100–300 ms after it is on air.
- Transmit has ~6 attribute writes (each a TCP round-trip to the Pluto), a DDS open/write, a 52-byte preamble (~13 ms),
  and the previous transmission's buffer stays open for its `signal.Duration + 300 ms` before the next can start.
  Earliest response ≈ **≥350 ms**.

That is ~100× too slow for a 2.7 ms window, and the receiver only covers channel 2 today (centre 868.75 MHz, 1 MHz analog
BW → ~868.25–869.25 MHz; channel 3 at 869.85 MHz is outside it). **Conclusion: reactive 2W over the *network* link is not
feasible.** Almost all of that budget is the TCP/libiio-over-network round-trips and the software buffer granularity, not
the radio itself.

### On-device (run the handshake on the Pluto)

The ADALM-Pluto is a Zynq-7010: a dual-core Cortex-A9 (~667 MHz) plus FPGA fabric, 512 MB RAM (rev C/D), running embedded
Linux with local `libiio`. Code running *on* the Pluto reaches the AD9361 over local AXI/DMA, not TCP over USB — this is
what removes the blocker. The network latency, the per-attribute TCP round-trips and the arbitrary 300 ms drain margin all
disappear; the actual response computation is a single AES block (microseconds). The AD9361 also has **fastlock profiles**
for channel switching in microseconds, which is how FHSS at 2.7 ms/channel is reachable at all.

This changes the problem from "impossible over the network" to "hard real-time embedded work", with these pieces and
risks:

- **A small on-device responder in C/C++** against local `libiio` with *small* DMA buffers (sub-millisecond, not 105 ms),
  that detects the actuator's `0x3C`, computes `0x3D`, and transmits within the window. Not .NET on the Pluto: GC pauses
  and the 512 MB/dual-A9 budget make managed code a poor fit for a hard real-time loop.
- **Scheduling jitter** is the chief risk. Stock Pluto Linux is not an RT kernel; a scheduler hiccup can blow a 2.7 ms
  deadline. Mitigations: isolate a core, `SCHED_FIFO`, lock pages, or — the robust answer — **offload the detect-and-reply
  and the hop timing into the FPGA** (HDL work: a 2-FSK demod/mod and a small sequencer). FPGA offload is the most certain
  but the most expensive path.
- **Hopping transmit** with preloaded fastlock profiles for the three channels.
- **Build/deploy**: cross-compile for ARM (the plutosdr buildroot toolchain), ship the binary to the Pluto, run it under
  the existing `raspi` deployment. The C# `OpenHomeRadio` stays the host-side driver for 1W; only the 2W hot path lives
  on the Pluto.

So the on-device route is genuinely the way 2W becomes possible, but it is a firmware project (C real-time loop, likely
FPGA offload), not a change to the managed library. It is still gated on the measurement below: if learn-mode enrolment
turns out to be slow and single-channel, even the host-side path might suffice and none of this is needed.

The one thing that could change this verdict: if VELUX's **learn-mode** enrolment is slower and non-hopping (human-paced,
single channel, with retries) rather than the full FHSS exchange above. That is unknown and must be **measured**, not
assumed.

## Experiments (indoor, no roof access, rain-proof — do these first)

The actuators are outside, but the remotes are indoors and the Pluto is attached locally. Everything here uses only the
remotes.

1. **Widen receive to all three channels.** Set `ReceiveCenterFrequencyHz` ≈ 869.05 MHz and `ReceiveBandwidthHz` ≈
   1.8–2.0 MHz so 868.25–869.85 MHz all fall in band (fits inside the 2.5 MS/s Nyquist of ±1.25 MHz around 869.05). Add a
   capture profile / CLI option for this; do not change the shared 1W default.
2. **Capture a real 2W exchange** between two of the user's own remotes (e.g. a remote-to-remote key copy, which on VELUX
   KLR/KLI is 2W). Record raw I/Q with `capture`, then decode offline. This yields the actual frames **and the measured
   inter-frame timing** — the number that settles feasibility.
3. **Measure the turnaround** between a `0x3C` and the matching `0x3D` in the capture. If it is tens of ms and
   single-channel during learn mode, re-evaluate. If it is the 2.7 ms FHSS exchange, 2W is off the table for this stack.
4. **Validate the 2W decoder and crypto against the capture:** parse `0x31/0x32/0x38/0x3C/0x3D`, recover the key from the
   captured `0x32` with `Encrypt2WKey`, and confirm it equals the known house key (the 2W analogue of `IoHomeKeys.Verify`).

## Implementation sketch (only if experiments clear it)

- `IoHomeCrypto`: add a 2W response-MAC IV (payload + checksum + 6 challenge bytes at offset 10) and a
  `Create2WResponse` helper. Crypto is the easy, fully-offline part and is already half-present.
- `IoHomeModem`: parse 2W frames (no MAC/sequence trailer); add channel-1/3 demod to the receive path.
- A new 2W state machine in `IoHomeClient` driving the pull/push sequence. This is where the timing blocker lives.
- `PlutoSdr`: only if timing demands it — a low-latency transmit path (skip the drain margin, pre-open the DDS) and
  channel-hopping transmit. Likely the hardest and least certain piece.

## Bottom line

The crypto and framing are tractable and partly done. The **timing of a hopping, reactive handshake is the real risk**,
and current evidence says it does not fit a network-attached Pluto. Spend the next effort on the indoor capture
(experiments 1–4) to get a measured turnaround before writing any transmit code — and try the 1W Down-then-Stop gesture
first, since it may remove the need for 2W entirely.
