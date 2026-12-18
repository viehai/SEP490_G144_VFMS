# Multiple daily PT slots

Goal: During PT purchase, let a learner select multiple non-overlapping recurring slots on the same weekday.

- [x] Add API tests for two daily slots, more than seven weekly slots, saved patterns and successful payment; retain duplicate/overlap rejection.
- [x] Add a component test that selects two Monday slots and removes one independently.
- [x] Replace the page's selection by weekday with selection by template ID. Keep every selected slot when refreshing availability and building the purchase pattern.
- [x] Align request size limits with the published weekly template (168 slots), while rejecting duplicate/unpublished/overlapping slots and existing PT/Yoga conflicts.
- [x] Run focused regression tests. Leave this change uncommitted; the previous member-calendar work is committed separately as requested.

Use existing scheduling, hold, payment and recurring-pattern serialization. Do not change rescheduling or freeze policies.

Validation: 28 PT unit tests, 3 client tests and 11 API integration tests passed. The existing held-slot test now uses a different learner for availability checks, matching the existing one-open-contract rule.

Browser verification: the supplied learner already had an active PT contract, so a new local test customer was created with the user's authorization. Verified selecting adjacent slots on the same weekday, independently deselecting/reselecting one slot, selecting eight weekly slots (four on each of Thursday and Friday), previewing all 12 purchased sessions across weeks, and existing busy-date deferral. No console errors. Stopped before holding slots, creating an order or paying.
