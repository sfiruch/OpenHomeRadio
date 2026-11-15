# Changelog

All notable changes to this project are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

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
