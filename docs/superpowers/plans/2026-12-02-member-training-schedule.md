# Member training schedule implementation plan

**Goal:** Add `/my-schedule`, a Monday–Sunday calendar combining the signed-in learner's PT and Yoga sessions.

**Architecture:** Extend the existing PT scheduling API and repository with a member-only weekly read. Reuse `PTWeeklyGrid` and the public member layout. No schema or dependency changes.

**Scope:** Customer/Member accounts; previous/current/next week; session type, time, trainer, status and detail link. Exclude cancelled sessions, payment holds, unconfirmed make-up sessions and Yoga waitlists. Respect Yoga booking start/end dates and never expose another learner's sessions.

- [x] Add API regression tests for mixed PT/Yoga weeks, ownership, excluded states, dates and authorization; run before implementation.
- [x] Add the weekly DTO, repository query, service and authenticated route.
- [x] Add `/my-schedule`, navigation entry, and accessible labels on the shared grid. Test mixed event rendering, duplicate numeric IDs across types, empty and failed requests.
- [x] Run focused API/client tests and inspect the final diff. Leave changes uncommitted for review.

Validation: 4 API integration tests, 24 client/navigation tests and 17 PT unit tests passed. Browser checks confirmed previous/current/next week navigation, empty weeks, PT contract links and attendance status. Fixed clipped calendar text with scoped CSS and refreshed the stylesheet URL. The signed-in account has no upcoming Yoga bookings, so mixed PT/Yoga data was verified in automated tests. After the browser fixes, all 4 API tests and 3 calendar component tests passed again.
