# Changelog

## [0.3.0](https://github.com/YuKitsune/VSCSExtension/compare/v0.2.0...v0.3.0) (2026-12-26)


### Features

* allow more than 8 frequencies, on tabbed radio pages ([#14](https://github.com/YuKitsune/VSCSExtension/issues/14)) ([321923f](https://github.com/YuKitsune/VSCSExtension/commit/321923f1ea55e6e1514a9b7bc89d7040f97c8a84))


### Bug Fixes

* Acknowledge incoming radio text messages ([7401fb2](https://github.com/YuKitsune/VSCSExtension/commit/7401fb2e6d69e3933004f3f38b60638c60f7963f))

## [0.2.0](https://github.com/YuKitsune/VSCSExtension/compare/v0.1.0...v0.2.0) (2026-12-23)


### Features

* Add ATIS monitor keys to listen to an aerodrome's ATIS ([#10](https://github.com/YuKitsune/VSCSExtension/pull/10))
* Add additional frequencies from `VSCSExtension.json` in the Add frequency dialog. The defaults are Guard (121.500) and Unicom (122.800) ([#12](https://github.com/YuKitsune/VSCSExtension/pull/12))
* Hold a Tx key to transmit on that frequency only ([#12](https://github.com/YuKitsune/VSCSExtension/pull/12))
* Reject an incoming hotline while a hotline or coldline call is connected ([#4](https://github.com/YuKitsune/VSCSExtension/pull/4))
* Show an outgoing call that the other end rejects as busy ([#4](https://github.com/YuKitsune/VSCSExtension/pull/4))
* Keep the call queue in the order that the calls rang in, with no limit. Answering a queued call ends the open call ([#4](https://github.com/YuKitsune/VSCSExtension/pull/4))
* Remember the positions and sizes of the normal and mini VSCS windows ([#11](https://github.com/YuKitsune/VSCSExtension/pull/11))
* Stop vatSys's Current Messages window while the extension runs ([#9](https://github.com/YuKitsune/VSCSExtension/pull/9))
* Remove the hover text from keys and buttons ([#10](https://github.com/YuKitsune/VSCSExtension/pull/10))


### Bug Fixes

* Rename the frequency chat window to Radio Messages, and show the frequencies in its title ([53a557e](https://github.com/YuKitsune/VSCSExtension/commit/53a557ef6feeffcca1052b567e5b30ea779a5e67))
* Add the AFV frequency group of a station in the Add frequency dialog ([076a839](https://github.com/YuKitsune/VSCSExtension/commit/076a8398a4d5563843b2b4f517dac4f5fb71d149))
* Show all sectors of the profile in the Add frequency dialog, including the controller's own ([77b8b61](https://github.com/YuKitsune/VSCSExtension/commit/77b8b616076eac984bedd3d63fbc4a068e74df0b))

## 0.1.0 (2026-12-21)

Initial release of the VSCS Extension.
