# Le Mans timing sectors

Checked 5 November 2026 against the ACO's [2026 timekeeping map, V1, 27 January 2026](https://www.lemanscup.com/en/race/document/download/2361), linked from the [official Road to Le Mans event page](https://www.lemanscup.com/en/race/road-to-le-mans-2026). The [2025 Le Mans supplementary regulations, Appendix 11, printed page 151](https://assets.lemans.org/explorer/pdf/courses/2025/24-heures-du-mans/regulations/2025-24-hours-of-le-mans-supplementary-regulations.pdf#page=151) give the same approximate chainages.

| Boundary | Official distance from finish line | Location |
| --- | ---: | --- |
| INT1: end of sector 1 | 1,899.1 m | Tertre Rouge, near T8 |
| INT2: end of sector 2 | 7,670.63 m | Approach into Mulsanne Corner, near T16 |
| Finish: end of sector 3 | 13,625.7 m centreline lap | Existing finish line |

The map distinguishes the start line (144.1 m after the finish) from the finish line. Its coloured safety-car zones, performance loops and camera sectors are not the three lap-timing sectors.

## Mapping to the simulator

The previous prefab gates were labelled Tertre Rouge Exit and Mulsanne Exit but actually intersected the racing trajectory around 3.7 km / 47 s and 9.25 km / 117 s. Their names were misleading.

The corrected `Le Mans Timing.prefab` places the gates using the official chainages on the repository's geographic road midline (`surface-24h.json`), aligned to the imported track and checked against the 2026-11-05 13.11.47 reference trajectory. A planar similarity fit gives scale 1.00155, rotation -2.00669 degrees, and nearest-path residuals of 4.08 m median / 7.17 m at the 95th percentile. Those residuals include lateral racing-line displacement; they are not a survey accuracy claim.

The existing finish detection plane anchors chainage zero. The geographic midline has a different origin, so applying the official distances directly to either that origin or the shorter racing-line length would misplace the splits. The finish gate and lap timing remain unchanged.

| Gate | World crossing-plane position (m) | Heading |
| --- | --- | ---: |
| INT1 | (873.1351, 24.6610, 2358.5382) | 80.3678 degrees |
| INT2 | (2375.7033, 21.2107, -2999.5413) | -163.3048 degrees |

Each gate's local box centre is `(0, 0, 0.5)` with depth 1, putting the **upstream detection face at the transform origin**. `LapSectorMark` times that face, not the box centre. The triggers retain their 80 m width / 25 m height / 25 m depth for reliable vehicle detection. Their vertical positions only provide trigger coverage; the sector boundaries lie across the road.

This is a map-based approximation to the real loops, limited by the official map's approximate chainages and differences between the geographic midline and simulator mesh. It substantially corrects the old locations but does not claim centimetre accuracy. The reference should cross INT1 around 27.6 s and INT2 around 95.6 s. Tests check that both gates cover the road once and face the local direction of travel.

The film's target sector times are an editorial **three-minute pace plan**, not official race data: 28.0 s / 69.5 s / 82.5 s, giving cumulative targets 28.0 s / 97.5 s / 180.0 s. The capture report compares actual cumulative elapsed time at each gate with those targets; sector feedback is not displayed in the film. Historical saved sector splits from before this change use the old boundaries and are not comparable; their lap totals remain comparable.
