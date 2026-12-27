# Changelog
## [Unreleased]
- README to be created

## [0.1.0] - 2026-12-27
### Changed
- Direction lookups, world saves and world restores create far less garbage
- Restoring a world scans the scene for GameObjects at most once

### Fixed
- `CleanUp` removes objects that have no GameObject
- Capsule collision no longer underflows on very short segments

## [0.0.1] - 2022-03-27
### Added
- Added physics for Spheres, Capusle, and Axis-Aligned Bounding Boxes (AABB)

[0.1.0]: https://github.com/jonjon007/SepM.Physics/releases/tag/0.1.0
[0.0.1]: https://github.com/jonjon007/DeterminisitcPhysicsExploration