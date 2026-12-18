# Transaction tags and filters

User request: distinguish locker, Yoga, PT and membership transactions; filter by type and last 3/6 months or custom dates.

- Add flags for all purchased service types to summary/detail contracts, derived from saved component terms; fall back to package components for legacy orders without terms.
- Filter purchaser-owned queries by category and inclusive Vietnam dates before count/paging. Preserve existing pagination calls with optional filter arguments. Reject unknown categories and reversed dates.
- Add small category badges and correct purchase descriptions. Use existing styling. Show filters even on empty results. Apply/reset returns to page 1 and pagination retains applied filters.
- Default: all categories and all time. Presets use calendar months from today's Vietnam date. Custom interval requires both dates.
- Verify integration category/combo/ownership/paging/date boundaries, validation, client filter query and empty state; run related regression tests. No Drive document changes or commit requested.

Progress: complete. New UI/API tests failed before implementation. Final checks: 43 unit tests, 29 client tests, 32 API integration tests passed; diff check clean. Read-only review found no important bugs. Existing dev/vinhloc working tree was clean at start. No browser verification, Drive edits, commit or push performed.
