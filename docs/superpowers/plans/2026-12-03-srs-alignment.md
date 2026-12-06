# SRS feature 3–6 alignment implementation plan

**Goal:** Implement the user's ten decisions, verify code first, then provide the requested SRS edits for the user to apply in Drive.
**Architecture:** Extend the existing trainer profile request. Reuse checkout refunds for uncollected keys. Derive announcement visibility from PublishedAt so scheduled posts become visible exactly on time without a new queue or schema.
**Spec:** User's numbered decisions of 2026-12-03 and Report-3 SRS (9).docx.
**Constraints:** Work on the existing dev/vinhloc checkout; no merge, push, automatic refund or source document overwrite. Existing immediate-post requests remain compatible. All stored dates are UTC; UI uses Vietnam time.

## Tasks
- [x] Add failing tests for direct specialization updates, manager dispute links, uncollected-key unapplied payments, scheduled announcement visibility and expiry validation.
- [x] Implement profile changes and Yoga package navigation using existing controls and validation.
- [x] Record the full paid amount for front-desk review when key pickup expires, once only; fix Manager PTSession notification routing.
- [x] Extend AnnouncementRequest with optional PublishAt; support future visibility, editing and archiving scheduled posts; add immediate/scheduled form choices and Vietnam-time conversion.
- [x] Run unit, client and integration tests, review diff and build. Review boundary cases: past publication times, expiry before publication, archived future posts, editing live posts, repeated expiry worker runs.
- [x] Provide the requested section / old text / new text list for manual Drive editing: multiple PT slots per day, eight-hour changes/cancellations (make-up proposals remain twelve hours), 20 lockers per zone, configurable deposit, VietQR at desk, schedule announcements, Yoga link and combined member calendar. The user chose manual document editing; no Drive document was changed.

## Progress
2026-12-03: Implementation authorized by user's explicit numbered decisions. No additional design approval needed. Code first, SRS copy after verification. Existing checkout is clean at cea800d.

2026-12-03: Code and regression fixes verified: build passed with zero warnings and errors; 2,715 executed tests passed. The final verification covered 30 SQL Server cases; 36 other SQL Server cases were not run. SRS edits were supplied as requested for manual application.
