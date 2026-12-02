# Explain PT preview adjustments

Scope confirmed by user: only the proposed schedule before payment.

- Mark each original busy occurrence in its calendar cell instead of leaving it empty.
- Pair original occurrences with replacement sessions in a visible table and on both calendar tiles.
- Focus the adjustment warning after the learner requests a preview.
- Report only missed original occurrences as Skipped; busy potential replacements are not additional missed sessions.
- Retain scheduling limits and all post-purchase behavior.

Tests: calendar rendering, replacement-candidate collision regression, existing PT booking flows. Verify the final preview in a browser without placing an order.

Verified: 4 focused client tests and 11 integration tests passed. Browser check confirmed the adjustment warning receives focus, the original 04/12/2026 06:00–07:00 cell explains the conflict, and its replacement 11/12/2026 07:00–08:00 refers back to that original. No console errors; no order or payment was created.
