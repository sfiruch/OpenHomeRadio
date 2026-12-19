# Changelog

All notable changes to this project are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.4.2]

### Fixed
- `PlutoSdr` reads both replies iiod sends to `WRITEBUF` (a status line before it reads the samples, then the bytes
  written). It used to read only the first, leaving every later command one reply behind: the connection silently fell
  out of sync, commands raced ahead of the radio without noticing its errors, and after the first send later
  transmissions could stop working.

## [0.4.1]

### Fixed
- `PlutoSdr` writes every radio setting (sample rate, bandwidth, frequency, gain) for each transmission. It used to
  skip a setting its connection had already written with the same value, so a long-lived instance kept transmitting
  with whatever another client of the radio (the CLI, another process) had set since, e.g. 10 dB less power.

## [0.4.0]

### Changed
- **Breaking:** `ISdrTransceiver.TransmitAsync` completes once the radio holds the samples, not once they have gone
  out. `PlutoSdr` no longer waits for the signal's duration plus 300 ms: it closes the buffer in the background once
  the signal has gone out, and the next transmission waits for that. Dispose the radio before the process exits, or
  the end of the last signal may be cut off; a receiver started right after a transmission may hear its tail.
  Cancellation no longer cuts a signal short that the radio already holds.

### Added
- `PlutoSdr` takes an optional `TimeProvider`.

## [0.3.0]

### Added
- `IoHomeClient.PairVeluxAsync`: VELUX-format 1W pairing.

## [0.2.0]

### Changed
- **Breaking:** Domino frame bytes 8–9 are one 16-bit little-endian counter. `DominoFrame.Counter` and
  `DominoClient.Counter` are `ushort`; `DominoFrame.Group` and `DominoDevice.Group` are removed, so a device is
  `new DominoDevice(address)`. The on-air format is unchanged: a former `Counter = 0x2A, Group = 0x20` is now
  `Counter = 0x202A`.
- `openhomeradio domino send` no longer takes a group argument; `--counter` is 16-bit.

## [0.1.0]

### Added
- `OpenHomeRadio.Sdr`: `ISdrTransceiver` and a thread-safe `PlutoSdr` (ADALM-PLUTO over iiod/TCP) with serialised
  transmission and one shared wideband receive stream for any number of subscribers.
- `OpenHomeRadio.Domino`: frames, modem and `DominoClient` (send commands, receive button presses).
- `OpenHomeRadio.IoHome`: single-way frames, crypto, modem and `IoHomeClient` (send, positions, pairing, receive),
  transmit frequency sweep, and `IoHomeKeys` (generate, recover from a key transfer, verify).
- `openhomeradio` command-line tool.
