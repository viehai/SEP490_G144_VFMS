# How to test dev/haiduc: check-in, yoga, workout plans

Branch `dev/haiduc`. Every feature below has a screen, in the shared Soft Black / Muted Red / Warm Neutral style (`VFMS_FRONTEND_GUIDELINES.md` §6). Swagger is only needed for the extra checks marked **API**.

## 1. Run it

Build once, then start each server in its own terminal, from the repo root. A server started this way keeps running until you press Ctrl+C.

```powershell
dotnet build src/VFMS.API/VFMS.API.csproj; dotnet build src/VFMS.Client/VFMS.Client.csproj
```
```powershell
# API (https://localhost:7148). Uses Windows login to the local VfmsDb, because the sa login in appsettings fails here.
$env:ConnectionStrings__DefaultConnection = 'Server=localhost;Database=VfmsDb;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true'; dotnet run --project src/VFMS.API --launch-profile https --no-build
```
```powershell
# Client (https://localhost:7246)
dotnet run --project src/VFMS.Client --launch-profile https --no-build
```

- Open the client in **Edge or Chrome**. The camera (Face ID and QR scanning) doesn't work in Claude's built-in browser.
- After a rebuild, press **Ctrl+F5** so the browser picks up the new code.
- **When a page shows an error, open the browser console (F12).** Every failed call on these pages logs one line that names it:
  - Format: `VFMS API <method> <path> -> <status> <code>: <message>`, for example `VFMS API POST api/check-ins/manual -> 409 Conflict ALREADY_CHECKED_IN: …`.
  - A 4xx line is a warning: a business rule refused the request. No response, a 5xx or a bad body is an error.
  - Codes made on the client: `NETWORK_ERROR` (API not running, TLS or CORS), `TIMEOUT`, `EMPTY_RESPONSE`, `INVALID_RESPONSE`. With `INVALID_RESPONSE` the line also says `(expected <DTO>)`: the API's response no longer matches the client's contract, usually after a change on one side.
  - Any other code comes from the API.
  - Camera and QR failures log the JavaScript function that failed, for example `Kiosk: vfmsQr.scan (qr-code.js) failed`.
- Swagger: https://localhost:7148/swagger. Log in with `POST /api/auth/login` (`{ "email", "password" }`), copy `accessToken` and paste it under **Authorize**.

### Gemini key (AI workout plans)

Without a key, plan generation falls back to the built-in standard plan. The key goes in **user-secrets**, which are stored in your Windows profile, outside the repo:

```powershell
dotnet user-secrets set "Gemini:ApiKey" "YOUR_KEY" --project src/VFMS.API
```

- Get a key at https://aistudio.google.com/app/apikey, then restart the API.
- The model is `gemini-3.5-flash-lite` (`Gemini:Model` in appsettings.json), with `gemini-3.5-flash` as the backup (`Gemini:FallbackModel`; empty turns it off). Each call may take up to 60 s (`Gemini:TimeoutSeconds`), and the member's page waits up to 130 s. `gemini-2.0-flash` and `gemini-2.5-flash` return 404 for new keys.
- Never put the key in `appsettings*.json`; those files are committed.

## 2. Test accounts (local VfmsDb)

| Role           | Email           | Password  |
|----------------|-----------------|-----------|
| Admin          | admin@vfms.vn   | Admin@123 |
| Manager        | manager@test.vn | Test@1234 |
| Staff          | staff@test.vn   | Test@1234 |
| YogaInstructor | yoga@test.vn    | Test@1234 |
| YogaInstructor (2nd) | huong.yoga@test.vn | Test@1234|
| Member         | member@test.vn  | Test@1234 |
| Member (demo)  | demo1@example.com, demo2@example.com, demo3@example.com | Test@1234 |
| Member (yoga only) | yoga1@example.com | Test@1234 |
| Member (yoga Trung bình) | yoga2@example.com | Test@1234 |
| Member (gym plan expired) | expired.gym@example.com | Test@1234 |
| Member (yoga plan expired, booking on hold) | expired.yoga@example.com | Test@1234 |

Member user id: `b7a2e8b5-23e2-4415-8679-357bb5c33ad3`. Use an InPrivate window to be signed in as two roles at once.

**Yoga demo data (29/11/2026).** Display names are real-looking; logins and passwords above are unchanged. Manager = Phan Quốc Việt, yoga instructor = Trần Minh Anh, member@test.vn = Nguyễn Thu Hà, demo1/2/3 = Lê Hoàng Nam / Phạm Ngọc Lan / Võ Thanh Tùng, yoga1 = Đặng Mai Phương, yoga2 = Bùi Quang Huy, expired.yoga = Hoàng Bảo Ngọc, expired.gym = Trịnh Gia Bảo. The Test classes are soft-deleted (`IsDeleted = 1`). The demo, in tab order on Quản lý Yoga:
1. Phòng tập: Phòng Sen, Phòng Trúc, Phòng Mây, Phòng Thiền.
2. Loại lớp: Hatha, Vinyasa, Ashtanga, Yin, each with a description.
3. Yêu cầu mở lớp: "Hatha Phục Hồi Buổi Sáng" from Trần Minh Anh, pending (approve or reject it).
4. Lớp & lịch học: "Vinyasa Khởi Động Buổi Trưa" is Nháp with no sessions (create sessions, then publish); "Hatha Nền Tảng Buổi Tối" is full (3/3) and Chưa bắt đầu, with Đặng Mai Phương and Nguyễn Thu Hà on the waitlist, first session 07/12; "Yin Restore" is Đã công bố at 1/3; "Hatha Morning" and "Zen Weekend" are Đang diễn ra; "Yin Thư Giãn Cuối Tuần" is Đã hủy with a reason that Nguyễn Thu Hà and Lê Hoàng Nam see in Lịch yoga của tôi.
Same time slot, different instructor and studio: "Hatha Thư Giãn Buổi Tối" (Trần Minh Anh, Phòng Sen, 2/2 members, Chưa bắt đầu) and "Vinyasa Năng Động Buổi Tối" (Lý Thanh Hương = huong.yoga@test.vn, phone 0900000005, made by Admin through `POST /api/admin/users/staff`; Phòng Trúc, 1/3, Đã công bố), both Tuesday and Friday 20:00–21:00 on 08/12 and 11/12. A cancelled class shows its reason on the instructor page `/pt/yoga` too.
Two more cases (29/11/2026, local database only):
- **Member banned for no-shows (GBR-84):** Phạm Ngọc Lan (demo2@example.com) missed all three sessions of the finished class "Hatha Sáng Cuối Tháng" (20/11, 24/11, 27/11; Võ Thanh Tùng came to all three). Booking any class as demo2 is refused with 403 `YOGA_BOOKING_SUSPENDED`, "Bạn không thể đặt lớp yoga đến 04/12/2026 08:00 vì đã vắng mặt 3 lần trong 30 ngày.", and she is skipped if she is on a waitlist when a seat frees. Her existing bookings stay. From 04/12 08:00 she can book again.
- **Instructor can't teach:** Trần Minh Anh is off sick 07–08/12. On 07/12 Lý Thanh Hương covers "Hatha Nền Tảng Buổi Tối" (17:30, shown as HLV thay on `/manager/yoga` and on Hương's `/pt/yoga`). On 08/12 Hương can't cover "Hatha Thư Giãn Buổi Tối" because she teaches "Vinyasa Năng Động Buổi Tối" at 20:00 (setting her is refused with 409 `YOGA_SESSION_CONFLICT`, "Huấn luyện viên đã có lớp từ 20:00 đến 21:00."), so that session is cancelled and Phạm Ngọc Lan and Võ Thanh Tùng got the cancel notification. The 11/12 session goes ahead.

Automatic changes (API running): Ashtanga Flow (0/3) is cancelled at 29/11 22:00 and Vinyasa Dynamic (2/3) at 30/11 22:00 for too few members (GBR-81); Yin Restore at 06/12 22:00 if still below 3; Hatha Nền Tảng Buổi Tối turns Đang diễn ra at 07/12 17:30.

The three demo members (Lê Hoàng Nam / Phạm Ngọc Lan / Võ Thanh Tùng (demo1/2/3), phones `0900000011`–`0900000013`) were made for the live check-in demo through the real flow: register, buy "Gym 1 Month" with cash, cash confirmed by staff (16/11/2026). The gym plan is valid to 15/12/2026. On 20/11/2026 each also bought "Yoga 1 Tháng" the same way (cash, confirmed by staff), valid 20/11 to 19/12/2026. They exist only in this local database. On 16/11 Demo Hai was left checked in and Demo Một checked out; on 17/11 Demo Một was checked in again at the front desk (gym check-in test).

Demo Yoga (`yoga1@example.com`, phone `0900000021`) has only a yoga plan. It was registered on 16/11/2026 and bought "Yoga 1 Tháng" (600.000 ₫, 30 days) on the home page with cash; staff confirmed the cash on `/staff/membership-cash-receipt` (order ORD-20261116-72A8729070BF). The yoga plan is valid 16/11 to 15/12/2026, and the account has booked Hatha Morning on mat 1.

Demo Trung Bình (`yoga2@example.com`, phone `0900000022`) was added on 25/11/2026 to test yoga plan levels, through the app's own API (no SQL, no DbInitializer): registered, bought **Yoga Trung bình 1 Tháng** (plan 6, level Trung bình, 800.000 ₫, 30 days, created on `/manager/membership-plans`) with cash (order ORD-20261125-30BF9D34F6A1, confirmed by staff), activated 25/11, valid to 24/12/2026, and booked Vinyasa Dynamic on mat 1 from the timetable. On `/yoga/schedule` it sees **Đặt chỗ** on Cơ bản and Trung bình classes and the "Mua gói có độ khó cao hơn…" note with **Mua gói** on Ashtanga Flow (Nâng cao).

**Demo accounts for cases you can't reach by waiting (25/11/2026).** Both were made through the app's own API: registered, bought a plan with cash, cash confirmed by staff, activated 25/11. Only the dates were then moved into the past with SQL on the local VfmsDb, because no screen or API can make a plan expire early. They exist only in this local database, not in DbInitializer. Their orders are dated 25/11 although the plans run from earlier dates, so the transaction history shows a purchase after the plan started; that comes from the SQL, not from a bug. Both accounts keep the **Member** role (nothing in the app removes it when a plan expires).

| Account | Data | What to try | What you should see |
|---|---|---|---|
| Demo Gym Hết Hạn, `expired.gym@example.com`, phone `0900000023` | Gym "3 Tháng" (order ORD-20261125-BD35C7BB7890), membership 21, **Expired**, 20/08 to 17/11/2026 | `/kiosk` with its `/my-qr` code; front desk `/staff/check-ins`, search `0900000023`; `/my-memberships` | Kiosk: "Từ chối truy cập… Trạng thái gói: Hết hạn." Checked through the API. The front desk and `/my-memberships` should also show the plan as expired; not checked on screen. |
| Demo Yoga Hết Hạn, `expired.yoga@example.com`, phone `0900000024` | "Yoga Trung bình 1 Tháng" (order ORD-20261125-42E6881D53E2), membership 22, **Expired**, 25/10 to 24/11/2026; booked **Vinyasa Dynamic** on mat 2 (booking 9, booked 20/11, while the plan was valid) | `/yoga/my-bookings`; `/my-memberships`; `/yoga/schedule`; book another class; the instructor's roster of session 18 (Vinyasa, 01/12 18:30, `/pt/yoga`, `yoga@test.vn`) | TC-YEXP / GBR-143 hold (section 5): under **Sắp tới**, Vinyasa keeps mat 2 with the **Tạm giữ** badge, the hold note and **Mua gói mới** (plans of level Trung bình); `/my-memberships` shows **Mua gói mới** on the expired plan; on the roster the member shows "Tạm giữ chỗ · gói yoga đã hết hạn" with no Có mặt / Vắng buttons, and a QR scan is refused (`YOGA_PLAN_ON_HOLD`); booking another class is refused with `MEMBERSHIP_REQUIRED`. Checked on 26/11 through the API (bookings `onHold: true`, level Intermediate; memberships level Intermediate; roster session 18 `onHold: true` for this member, `false` for Demo Trung Bình). Also checked on screen on 26/11: Sắp tới, **Mua gói mới** → plans of level Trung bình (banner "Các gói dưới đây đăng ký được lớp Trung bình."), and `/my-memberships`. The instructor roster was checked through the API only. Buying a new Trung bình or Nâng cao plan lifts the hold, and the demo then stops working; reset the dates with the SQL below and cancel the new membership. |

To make them expired again after testing a renewal, rerun (SQL Server needs `-I`):
```powershell
sqlcmd -S localhost -d VfmsDb -E -I -Q "UPDATE MemberMemberships SET StartDate='2026-08-20', EndDate='2026-11-17', MembershipStatus='Expired' WHERE Id=21; UPDATE MemberMemberships SET StartDate='2026-10-25', EndDate='2026-11-24', MembershipStatus='Expired' WHERE Id=22;"
```

Data that already exists:
- The member has "Gym 1 Month" (order ORD-20261112-367A858627B3, paid in cash), valid 12/11 to 11/12/2026, and "Yoga 1 Tháng" (order ORD-20261120-D5FCE39ABCD6, paid in cash, confirmed by staff), valid 20/11 to 19/12/2026.
- The member's face is registered.
- Yoga: Phòng Sen (floor 2, 20 mats), Phòng Trúc (floor 1, 20 mats), Phòng Mây (floor 1, 30 mats) and Phòng Thiền (floor 2, 15 mats); class types Hatha, Vinyasa, Ashtanga and Yin; one instructor, Trần Minh Anh. Classes (all published, sessions to 31/12/2026). The "registration closes" time is gym time:

  | Class | Type, level | When | Studio | Mats | First session | Registration closes |
  |---|---|---|---|---|---|---|
  | Hatha Morning | Hatha, Beginner | Thu 08:00–09:00 | A | 10 | 19/11 | 18/11 17:00 (closed) |
  | Zen Weekend | Yin, Beginner | Sat, Sun 08:00–09:30 | A | 20 | 28/11 | 27/11 22:00 |
  | Ashtanga Flow | Ashtanga, Advanced | Mon, Wed, Fri 06:30–07:45 | B | 12 | 30/11 | 29/11 22:00 |
  | Vinyasa Dynamic | Vinyasa, Intermediate | Tue, Thu 18:30–19:45 | A | 15 | 01/12 | 30/11 22:00 |
  | Yin Restore | Yin, Beginner | Mon, Wed 20:00–21:00 | B | 10 | 07/12 | 06/12 22:00 |

  The last four were added on 19/11/2026 through the Manager API (not SQL, not DbInitializer), so they exist only in this local database. A class must be published at least 7 days before its first session (GBR-77), and its registration deadline must be on or before its start date. That is why they start from 28/11. The yoga plan keeps selling until the last deadline, 06/12 22:00.
  - The member's active booking is on **mat 5** (booking 1, mat 3, was cancelled during testing).
  - Session 3 was added for 16/11 at 19:07 for an attendance test; its roster is submitted (member Có mặt), so it's locked. Add a new "now" session (section 5) to test attendance again.

## 3. Check-in and check-out

### Kiosk: `/kiosk`

Staff or Manager opens the gate kiosk. Members present their registered face or personal QR at the gate. A locked member account is refused for both entry and exit at the kiosk and front desk.

**One scan decides the direction.** A member who is outside gets **CHECK-IN**; a member who is inside gets **CHECK-OUT**.

**Scanning is hands-free (23/11/2026).** There are no scan buttons.
1. Open `/kiosk` and allow camera access. The camera starts by itself; the face models take a few seconds to load the first time ("Đang mở camera và tải mô hình nhận diện…"). If the browser refuses the camera, press **Bật camera**.
2. While it shows "Đang chờ khuôn mặt hoặc mã QR…", stand in front of the camera **or** hold a QR code in the middle of the frame. It checks the camera a few times a second: QR first, then face.
3. After a successful scan it shows "Mời bạn rời khỏi khung hình để người tiếp theo quét." and waits until that person (same face) or that QR code has been out of view for about 1.5 seconds. **Step out of the frame before the next scan**; otherwise the same person would be checked straight back out.
4. After a refused scan it waits 3 seconds and tries again. A QR code it already sent is not sent again while it stays in view; once the code leaves the frame it can be scanned again (for example to check out).
5. **Beep (25/11/2026):** one short beep on check-in, two on check-out (WebAudio, no sound file). The kiosk opens by itself, so some browsers keep sound off until someone touches the screen or presses a key once; after that it beeps. A refused scan makes no sound.

Test it in Edge with a real camera: check in with your face, step away, come back: you are checked out. Try it with a QR from `/my-qr` on a phone too.

Things that look like errors but are the rules:
- **No wait between visits (23/11/2026):** the old 15-minute anti-passback rule is gone. A member can check in again right after checking out. Checking in while already inside is refused (409, "Hội viên này đang ở trong phòng tập. Hãy check-out trước.").
- **QR codes (25/11/2026)** work **all gym day**, until 24:00 gym time, for check-in, check-out and yoga attendance; scanning does not use them up. Opening `/my-qr` again shows **the same code** (`GET /api/my-qr`). **Tạo mã mới** (`POST /api/my-qr`) replaces it, and the old one stops working. The next day `/my-qr` gives a new code. To test: open `/my-qr`, note the first characters of the text code, reload: they are the same; check in and then check out at `/kiosk` with that one code.
- "Từ chối truy cập: không tìm thấy gói hội viên còn hiệu lực hoặc không xác thực được khuôn mặt/mã QR…" means one of these:
  - the face didn't match, or the QR expired (after 24:00) or was replaced by Tạo mã mới (code `SCAN_NOT_RECOGNISED`; for a QR the kiosk adds how to make a new code);
  - the member has no active Gym, Yoga or PT plan. The kiosk returns `ACCESS_DENIED` and shows the plan status, for example "Hết hạn" or "Chưa có gói".

### Member pages

- `/my-qr` (Customer, Member): the check-in QR image, "Dùng được đến hết ngày dd/MM/yyyy" and a **Tạo mã mới** button.
- `/face-id` (Customer, Member): consent, camera capture, delete.
- The profile page's **TIỆN ÍCH HỘI VIÊN** box links to these pages, the yoga schedule and the workout plan.

### Front desk: `/staff/check-ins` (Staff, Manager)

1. **Check-in thủ công:** search by name, phone (`0900000004`) or order number, then press **Check-in**. The button is off for members without an active membership; a member already inside shows "Đang trong phòng tập".
2. **Đang có mặt:** who is inside, the occupancy, today's check-ins and the peak flag. **Check-out** on a row asks once, then records the staff member who did it.
   - The list **updates itself every 5 seconds**, including check-ins and check-outs made at the kiosk or another desk. The line under the title shows "Trực tiếp · cập nhật lúc HH:mm:ss", or "Mất kết nối, đang thử lại…" while the API is down. A new row is tinted.
   - A filter that matches no one shows "Không tìm thấy kết quả phù hợp." (MSG-01); the occupancy cards still count everyone.
3. A member can be checked in again right after being checked out; there is no waiting time.

**Live demo (two front desks):**
1. Edge window A (normal): sign in as `staff@test.vn`, open `/staff/check-ins`. Don't touch it from now on.
2. Edge window B (InPrivate): sign in as `manager@test.vn`, open `/staff/check-ins`.
3. In B, search `0900000011` and press **Check-in**. Within 5 seconds A shows Lê Hoàng Nam, and "Đang có mặt" goes up by 1.
4. In B, press **Check-out** on that row. Within 5 seconds the row leaves A.
5. Repeat with `0900000012` and `0900000013`, or check the same member in again right away: there is no waiting time any more.
6. The kiosk works the same way: a scan at `/kiosk` shows up in A within 5 seconds.

### API (Swagger)

- **Kiosk endpoints:**
  - `POST /api/kiosk/scan` checks in or out on its own.
  - `POST /api/kiosk/check-in` and `POST /api/kiosk/check-out` still exist.
  - Body for all three: `{ "qrToken": "<token from GET /api/my-qr>" }` or `{ "descriptor": [128 numbers] }`.

## 4. Workout plan: `/workout` (Member)

1. Fill in the survey.
2. Tick the **Gemini consent** box. The button changes to **Lưu khảo sát & tạo giáo án**.
3. Press it. The survey is saved and a new plan is generated, and the old plan is archived. Without consent, the button only saves the survey.

Then try the rest:
- tick exercises done (the progress counter goes up);
- **Đổi bài tập** to swap an exercise;
- check the plan history.

How to tell which plan you got:
- **AI plan:** its name follows your goal, and the header doesn't say "Giáo án tiêu chuẩn".
- **Standard plan:** shows "Dịch vụ AI tạm thời không khả dụng…". It means there's no key, or both models failed or took longer than 60 s each. The API log line `Gemini returned HTTP …` now includes Google's own error message.
- **Why AI plans kept failing (25/11/2026):** the key was fine. Google answered **HTTP 503 "This model is currently experiencing high demand"** for `gemini-3.5-flash-lite`, and the app gave up on the first error, so AI Studio counted the calls with 0 successes. The first fix retries a busy reply (500, 502, 503 or 504) up to 3 times, 1 s then 2 s apart; with only that fix, other errors and a timeout fell back at once (for today's behaviour see **Backup model** below). Right after the first fix, the first plan still fell back after 3 busy replies, and the second came from Gemini on its first attempt. So retries help only while a busy spell is short; a retry rescuing a plan is covered by `GeminiWorkoutPlanGeneratorTests` but has not yet been seen against the real API. In direct calls `gemini-3.5-flash` answered in about 5 s, and one `gemini-3.5-flash-lite` call took 22 s, close to the old 25 s timeout.
- **Backup model (25/11/2026, later):** when the main model stays busy (3 busy replies), times out, can't be reached or is unknown (404), the plan is asked once more from `gemini-3.5-flash`; a bad key, a 429 quota error or an unusable reply still falls back at once. A plan from the backup shows "gemini-3.5-flash" next to "Tạo lúc" on `/workout`. Live check through the API as `member@test.vn`: lite answered 503 three times, then flash returned an AI plan in about 30 s in total. With the earlier 40 s limit, the same flow fell back because flash took longer than 40 s, so the limit is now 60 s. A plan can therefore take up to about 2 minutes before the standard plan appears. Logs: `Gemini model … is unavailable; trying gemini-3.5-flash.`
- **Machines on each exercise (26/11/2026):** each plan row shows "Máy: {name} · {code}" when the exercise uses a machine (`PlanItem.EquipmentId`, no new column). For an AI plan Gemini picks the machine from the gym's working machines (one per machine name is sent, so the prompt stays short); an unknown or broken machine id is dropped and the exercise kept. A standard (fallback) plan copies the template's machine while it still works. Plans made before this change show no machine until a new plan is generated. Exercises without a machine (Plank, Push-up…) show no machine line.
- **Đổi bài tập:** opens a panel with **Cùng nhóm: {group}** (default) or **Tất cả nhóm**, a **Bài tập** list (grouped by muscle group) and a **Máy** list that keeps the current machine (choose "Không dùng máy" to clear it). A group with no other exercise (Đùi sau) shows every group with a hint.
- **Local machines (your VfmsDb only, not in git, not in DbInitializer):** 3 categories and 11 machines were added on 26/11 through HungND's Manager equipment API: Máy chạy bộ CD-0001/0002, Xe đạp tập CD-0003/0004, Máy chèo thuyền CD-0005, Máy đạp đùi ST-0001, Máy kéo xô ST-0002, Máy kéo cáp ST-0003, Ghế tập tạ FW-0001, Giàn tạ squat FW-0002, Xà đơn FW-0003. SQL then linked the template plans' items to them. The scripts are in the session notes folder (`local-machines-setup.sh`, `local-machines-fix-names.sql`). Checked: a new AI plan for `member@test.vn` gave Lat Pulldown → Máy kéo xô, Leg Press → Máy đạp đùi, Stationary Bike → Xe đạp tập.
- **Manager: `/manager/exercises` (menu "Bài tập")** lists the exercise catalog (filter by muscle group and status), adds and edits exercises (name, nhóm cơ from a fixed list, độ khó, short guide, image and video links) and **Ngừng dùng / Dùng lại**. Exercises are never deleted: a stopped one is no longer offered to the AI or in Đổi bài tập, but plans that have it keep it. Machines themselves stay on `/manager/equipment`.
- **Default machine per exercise (26/11/2026, migration `AddExerciseDefaultMachine`, nullable `Exercises.EquipmentId`):** the exercise form on `/manager/exercises` has **Máy tập mặc định** with one option per machine name (just the name, e.g. "Xe đạp tập"), plus "Không dùng máy". With no machines at all, the list is disabled and links to Thiết bị. The catalog row shows "· Máy: {name}". How it's used:
  - The AI's machine wins. The default fills in only when the AI, or the standard plan's template, gives the exercise no working machine.
  - The default stands for the machine name: if the picked unit is broken, another working unit with the same name is used. If none works, the exercise gets no machine.
  - In **Đổi bài tập**, picking another exercise preselects a working unit of its default machine, and the member can still change it. An exercise with no default keeps the current machine (unchanged from before).
  - Try it: set Stationary Bike → Xe đạp tập, then generate a plan with no Gemini key (standard plan) and check its row shows "Máy: Xe đạp tập".
  - API: `GET /api/manager/exercises/machines`; `POST`/`PUT /api/manager/exercises` take `equipmentId`. An unknown id gives `EXERCISE_MACHINE_NOT_FOUND`.
  - ERD: the Drive file *VFMS Erd v2 - TrainerRole.drawio* (new link, the old file is in the trash) shows `Exercise.EquipmentId` (FK) with a zero-or-one line from Equipment. PurchaseProposalReview moved down 40 px to make room. The local `docs/` copy is the same file.
- **Image and video on each plan row (26/11/2026):** when the exercise has an image link, the row shows the whole picture under the exercise text: 240×180 on a computer, about 146 px wide on a phone. It loads lazily and doesn't jump the list. Pressing the picture (or its corner icon) opens it full size over the page; **Đóng**, Esc or a click outside closes it. When the exercise has a video link, the row shows a **Xem video** button that opens the link in a new tab. Both links come from `/manager/exercises`. Checked 26/11 as `member@test.vn`: Dumbbell Curl, which already had an image link in the local DB, shows its picture and opens full size. A sample video link was then added to Dumbbell Curl on `/manager/exercises` (local VfmsDb only, a YouTube search for "dumbbell biceps curl"), and its row shows **Xem video** (new tab). Clear that field on `/manager/exercises` to remove it. The page's Tailwind file is prebuilt (teammate's file, not rebuilt here), so new sizes use inline styles.

## 5. Yoga

| Page | Sign in as | Try |
|---|---|---|
| `/manager/yoga` | Manager | Studios (create, edit, deactivate), class types, classes (create, publish, cancel), sessions. Sessions are made by weekday: after **Lưu** on a new class its **Buổi học** panel opens; pick days (T2…CN), start time and room, then **Tạo lịch** makes one session per chosen day from the class start to end date (`POST /api/yoga/classes/{id}/sessions/weekly`). Days that already have a session, are past, or (published class) are within 7 days are skipped and counted. If any date clashes (room or trainer busy, room too small) nothing is saved and the message names the date. **Sửa** still changes one session's date |
| `/yoga/schedule` | anyone | A week timetable (days across, start times down; a day-by-day list on phones) with free mats, filters and next/previous week. A week with no classes still shows the empty grid. `?date=yyyy-MM-dd&classId=N` opens the week of that date, scrolls to class N and outlines it in red |
| `/pt/yoga` | YogaInstructor | This week's assigned sessions with booked members, and **Điểm danh** per session |
| `/pt/yoga/class-requests` | YogaInstructor | Ask the Manager to open a class (see "Class opening requests" below); the Manager answers on `/manager/yoga` → **Yêu cầu mở lớp** |
| `/yoga/my-bookings` | Member | Upcoming (with cancel), past (Có mặt / Vắng) and waitlist tabs |
| `/staff/yoga` | Staff | The day's sessions; **Điểm danh** opens the roster |

**Yoga plan levels (25/11/2026; rules GBR-113…124 in the SRS BR table; messages MSG-50…53):**
- Every yoga plan has a level: **Cơ bản**, **Trung bình** or **Nâng cao**. A higher level includes the lower ones: Cơ bản books Cơ bản classes, Trung bình books Cơ bản and Trung bình, Nâng cao books every class.
- Manager, `/manager/membership-plans` → **Thêm gói mới** → **Loại dịch vụ: Yoga** shows a required **Cấp độ yoga** dropdown; its hint lists the classes the level books. Saving without a level is refused ("Hãy chọn cấp độ yoga…", `YOGA_LEVEL_REQUIRED`). The list shows **Yoga · Trung bình**.
- **Buyers keep the level they bought.** Once a yoga plan has an order or a membership, its level can't be changed (`YOGA_LEVEL_LOCKED`, "Gói đã có người mua nên không đổi được cấp độ…"); create a new plan for another level. Name, price, term and status can still be edited.
- **The local plan "Yoga 1 Tháng" has no level after the migration and has buyers**, so it shows **Yoga · Chưa có cấp độ · không bán**, stays hidden from every catalog and can't get a level. Its buyers (Demo Yoga and the demo members) keep booking every class until their membership ends, and can't buy or extend it again.
- A yoga plan sells only while a bookable class **at or below its level** exists. Example: if only Nâng cao classes are open, Cơ bản and Trung bình plans are hidden and refused at checkout (`PLAN_NOT_PURCHASABLE`).
- **Timetable `/yoga/schedule`, for everyone.** Each class you have not booked shows one of:
  - signed out, or signed in without a usable yoga plan (a Customer, or a Member with only a gym plan): **Mua gói và đăng ký**;
  - a yoga plan of a lower level: the amber note "Mua gói có độ khó cao hơn để được đăng ký." with an up-arrow icon, and an outline **Mua gói** button;
  - a plan that covers the class: **Đặt chỗ** / **Đăng ký hàng chờ**, as before.
  Both buy buttons open `/membership-plans?type=yoga&level=…&classId=…&date=…&className=…`: only the plans that book that class, under "Các gói dưới đây cho phép đăng ký lớp X (level)", with **Xem tất cả gói Yoga**. The timetable asks `GET /api/yoga/my-plan` (any signed-in user) for `{ hasPlan, maxLevel }`.
- Booking a class above your plan's level through the API is refused with 403 `YOGA_LEVEL_NOT_COVERED` ("Gói yoga của bạn chưa bao gồm lớp Nâng cao…"); no yoga plan at all is still `MEMBERSHIP_REQUIRED`. Joining the waitlist follows the same rule.
- **Coming back to the class.** The filtered plans page remembers the class (sessionStorage `vfms.yoga.pendingClass`). When an order with one of those plans is **Paid**, the checkout page shows "Kích hoạt gói trong Gói của tôi, rồi đăng ký lớp đã chọn." and **Đăng ký lớp X ngay**, which opens the timetable on that class. Booking is not automatic: activate the plan in `/my-memberships`, then pick a mat.
- **Plan details (two pages since the 25/11 merge of main):**
  - **Main's page `/membership-plans/{type}/{id}`** (for example `/membership-plans/yoga/6`) opens when you click a plan name on `/membership-plans` or on the home page cards. For a yoga plan it shows **Cấp độ Yoga** (it used to show "Dòng lớp Yoga"), plus reviews and suggested plans.
  - **This branch's page `/membership-plans/{id}`** (for example `/membership-plans/6`) is no longer linked; open it by typing the URL. It shows the price, term, description and, for yoga, the level, "Đăng ký được lớp: …" and the classes it can book in the next 4 weeks, each linking to the timetable. A plan that is not on sale shows "Gói này không còn mở bán hoặc không tồn tại."
- **Classes at the same time.** Two classes may share a time slot when both the studio and the trainer differ (same studio or same trainer is still `YOGA_SESSION_CONFLICT`). On the desktop timetable the cell shows an **N lớp cùng giờ** chip and lists them by studio; the phone list orders a day by time, then studio.
- The class-type link on yoga plans ("Dòng lớp") is gone: only the level decides which classes a plan books.

**Yoga plans (sell and buy):**
- Manager, `/manager/membership-plans` → **Thêm gói mới**: pick **Loại dịch vụ: Yoga**, then **Cấp độ yoga** (required). The type can't be changed after the plan is created. The list has a **Dịch vụ** column and a filter.
- Customer or Member, home page → **GÓI THẺ & LỊCH TẬP** → **YOGA STUDIO** tab: only yoga plans are listed (the GYM MEMBERSHIP tab lists only gym plans). **Thêm gói tập** → choose **Tiền mặt tại quầy** or VietQR → **Tạo đơn thanh toán**. Signed-out visitors see the same plans from the database (the catalog API `GET /api/membership-plans` is public), with **Tạo tài khoản** (to `/auth/register`) and a small **Đăng nhập để mua** link instead of **Thêm gói tập**; Staff, Manager and other roles see the plans with a note that only customers and members can buy. The old hard-coded sample cards are gone, but the cards keep their look and are filled from the plan:
  - the plan's **Mô tả** (description) gives the text: the first line is the short tagline under the name, and every further line is one ✓ benefit. A one-line description shows only the tagline.
  - "Tương đương X ₫ / tháng" is the price divided by the term in 30-day months (365 days = 12 months).
  - "TIẾT KIỆM N%" is worked out against the dearest per-month plan on the same tab (rounded down), so it is never typed by hand. There is no "PHỔ BIẾN NHẤT" badge any more, because no plan field says which one is popular.
  - Cards are sorted from the shortest term to the longest.
- **YOGA STUDIO tab: real yoga classes, then the yoga plans.** The tab first shows one card per real yoga class in the old class-card style, for everyone (signed in or out), from the public timetable `GET /api/yoga/schedule` for today plus 27 days. Under them, "Gói Yoga" lists the yoga plans to buy, because a class needs a yoga plan to book. Each class card shows:
  - the status pill on the "YOGA STUDIO" row: **HẾT HẠN** (grey) once the class's registration deadline has passed; **HẾT CHỖ** (red) when the class is Full or has no free mat, so new bookings go on the waitlist; the labels are kept short so the pill stays on one line beside "YOGA STUDIO" even on a tablet; **SẮP ĐẦY** (amber) when at most 20% of the mats are free; otherwise **CÒN CHỖ** (green).
  - the class type and instructor, the weekday chips (T2…CN) with the time for each time slot, the studio and floor, and the difficulty in Vietnamese (Cơ bản / Trung bình / Nâng cao).
  - free mats ("Còn 8 / 10 chỗ") and the registration deadline in gym time.
  - **Đăng ký lớp**: signed in it goes to `/yoga/schedule` on the week of the class's first session, with the class outlined, to pick a mat; signed out it goes to `/auth/register`. After the deadline there is no button, only "Đã hết hạn đăng ký".
  - There is no price on a class card: classes have no price of their own, you pay for the yoga plan. The old sample price lines ("1.450.000 ₫ / tháng (12 buổi)") were invented.
  - To support the deadline pill, the schedule response (`YogaSessionResponse`) now also carries `registrationDeadline` (UTC).
  - In the local database there are five classes (see section 2): Hatha Morning shows **HẾT HẠN** (its registration closed on 18/11), the other four show **CÒN CHỖ** until their registration closes between 27/11 and 06/12.
- **Gym plans in the local database (17/11/2026).** Three gym plans copied from the old sample cards were created through the Manager API: **3 Tháng** (2.400.000 ₫, 90 days), **6 Tháng** (4.200.000 ₫, 180 days) and **1 Năm (12 Tháng)** (7.200.000 ₫, 365 days). "Gym 1 Month" (500.000 ₫) was set to **INACTIVE**, so it is no longer sold; members who bought it keep their memberships. The old freeze-day lines ("Bảo lưu thẻ (Freeze): tối đa 15/30/60 ngày") were left out, because no freeze policy is set up in this database (FreezePolicies and FreezePolicyTierQuotas are empty). These plans are only in this local database, not in DbInitializer.
- **A yoga class needs an active yoga trainer.** A class's trainer counts as active only while the account status is **Active**, the account is not banned, and it still has the **YogaInstructor** role (`YogaClassRules.ActiveInstructor`). If the trainer fails any of these, the whole class is hidden. It disappears from the public timetable `/yoga/schedule` and the home page YOGA STUDIO cards. Booking it, or opening its mat map, returns "Yoga class not found." (404). Publishing it is refused with `YOGA_INSTRUCTOR_INACTIVE`. It also no longer counts as a bookable class, so on its own it does not keep yoga plans on sale. The Manager still sees it on `/manager/yoga` and can assign an active trainer. Members already booked keep their bookings. The trainer dropdown already lists only Active accounts, and now leaves out banned ones too. To test: there is no Admin page for this in the client yet. Signed in as Admin, call `PATCH /api/admin/users/{userId}/lock` in Swagger for "Trần Minh Anh" (user id `c85e1592-122e-4809-bdc6-839aefb9dd9b`), or remove the role with `PUT /api/admin/users/{userId}/roles`. Every local class disappears from the Yoga tab and "Yoga 1 Tháng" stops selling. `PATCH /api/admin/users/{userId}/unlock` brings them back.
- Yoga plans are sold only while at least one yoga class **their level covers** can be booked: a published class (Open, or Full with a waitlist) whose registration deadline hasn't passed (`YogaClassRules.Bookable`, the same rule as booking). Otherwise the yoga tab says "Hiện chưa có gói Yoga mở bán.", the plan's catalog page is not found, and buying it is refused with `PLAN_NOT_PURCHASABLE`. The Manager still sees and edits the plan. Gym plans are not affected. To test: cancel every yoga class on `/manager/yoga`, or let their registration deadlines pass. In the local database the last registration deadline is Yin Restore's, **06/12/2026 22:00** (gym time), so "Yoga 1 Tháng" stops selling then: create and publish another class on `/manager/yoga` to keep selling yoga plans.
- Payment is the same as for gym plans. With cash, staff enter the order number and amount on `/staff/membership-cash-receipt`; VietQR is confirmed by the bank webhook. After payment a Customer becomes a Member, and `/my-memberships` shows the plan with **Dịch vụ: Yoga**.
- At both the kiosk and the front desk, any one active Gym, Yoga or PT plan permits check-in (GBR-89), including a standalone PT contract. An unlocked member with an open visit can check out even if their last plan has since expired (GBR-91). Locking the account blocks both actions.
  - During a PT appointment, check in and out at the kiosk or front desk. The visit appears in the facility log. After the session ends, confirm that it shows **Chờ PT điểm danh** and the PT credit balance is the same the next day. Open the session as its trainer, record **Hội viên có mặt** and verify that exactly one session is used.
  - At `/staff/check-ins`, look up Demo Yoga (`0900000021`) while their Yoga plan is active. The desk should show **Còn hiệu lực**. Check in at the desk, then scan the member’s QR code at the kiosk to check out. Repeat with a member whose only active plan is PT.
  - Still open to Customers and to yoga-only members, because they need no plan: `/workout` (AI workout plan), `/face-id`, and `/my-qr` (yoga attendance scans it). Equipment-issue reports stay open to every Member.
- API: `POST /api/manager/membership-plans` takes `"serviceType": "YOGA"` (default `GYM`) and, for yoga, `"yogaDifficultyLevel": "Beginner" | "Intermediate" | "Advanced"`; `GET /api/membership-plans?serviceType=YOGA` and the manager list filter by it.

**Weekly sessions must match "buổi/tuần" (25/11/2026):** on `/manager/yoga` → a class's **Buổi học** panel, the weekday chips allow exactly as many days as the class's sessions per week. Under them "Đã chọn x/N ngày" counts; once N are picked the other days grey out (unpick one to change) and **Tạo lịch** turns on only at N/N. The API refuses another count with 400 `YOGA_SESSION_DAYS_COUNT`. Try the class TEST (2 buổi/tuần): pick T2 and T4, T3 is greyed out.

**My next class, `/yoga/my-bookings` → Sắp tới (25/11/2026):** classes are sorted by their next session. The nearest one is a highlighted card, "Buổi yoga tiếp theo của bạn", with a red date block (weekday, day, month), a countdown in gym time ("Hôm nay · còn 3 giờ" or "Ngày mai" in amber; "Còn 6 ngày"), the time, the studio and the mat ("Thảm do phòng tập xếp" when none). Other bookings use the same layout in plain cards. Cancelling works as before. Try it as Demo Trung Bình (section 2): Vinyasa Dynamic, Thứ 3 01/12, Studio A, mat 1.

**A booked class when the plan expires (decided 26/11/2026, GBR-143, "hold"):** the booking keeps its mat but is **on hold** on any session date the member has no usable yoga plan covering the class level.
- **Member, `/yoga/my-bookings` → Sắp tới:** badge **Tạm giữ**, note "Gói yoga của bạn đã hết hạn nên chỗ đang được tạm giữ…", no countdown, and **Mua gói mới** (opens `/membership-plans?type=yoga&level=…`, only plans that book that level, banner "Các gói dưới đây đăng ký được lớp …"). A held class is never the highlighted "Buổi yoga tiếp theo".
- **Instructor roster:** the member shows "Tạm giữ chỗ · gói yoga đã hết hạn. Không điểm danh, không tính vắng." instead of Có mặt / Vắng; the roster submits without a mark for them, and no row is written (not counted absent). A QR scan, or a "Có mặt" sent anyway, is refused with `YOGA_PLAN_ON_HOLD`.
- **Late cancel while held:** not a no-show. **Waitlist:** a member without a covering plan is skipped when a seat frees.
- **`/my-memberships`:** an expired yoga plan has **Mua gói mới** (yoga plans are never extended), filtered to its level; an old plan without a level opens the plain yoga tab.
- **Buying a covering plan** lifts the hold once that plan is usable (nothing is stored): a paid plan first waits for activation, so activate it on `/my-memberships` (**Chọn ngày kích hoạt**); from its start date the hold is gone. Until then Sắp tới still shows **Tạm giữ**. A lower-level plan does not lift it.
- Test cases TC-YEXP-01…07 are below; the automated test is `YogaPersistenceTests.ExpiredYogaPlanHoldsTheBookingUntilANewPlanIsBought`. Demo account: `expired.yoga@example.com`.

**Setup for every case:** member M has a usable yoga plan, books class C (sessions run past the plan's end date), then
the plan reaches its end date (status Expired). C still has sessions after that date.

| ID | Steps | Expected |
|---|---|---|
| TC-YEXP-01 | M opens `/yoga/my-bookings` → **Sắp tới** | Booking still Confirmed with its mat, badge **Tạm giữ**, note "Gói yoga của bạn đã hết hạn nên chỗ đang được tạm giữ…" and a **Mua gói mới** button (plans of the class level). It is never the highlighted "Buổi yoga tiếp theo". |
| TC-YEXP-02 | Instructor opens the roster of C's next session; M shows their QR | M is listed with "Tạm giữ chỗ · gói yoga đã hết hạn" instead of the Có mặt / Vắng buttons. The scan is refused with `YOGA_PLAN_ON_HOLD`; a submitted "Có mặt" for M is refused too |
| TC-YEXP-03 | M tries to book another class (or C again after cancelling) | Refused, `MEMBERSHIP_REQUIRED` |
| TC-YEXP-04 | M was on C's waitlist; a seat frees after M's plan ended | M is skipped; the next waiting member with a covering plan is placed in the seat |
| TC-YEXP-05 | M buys a covering plan, then the next session comes | The hold is lifted once the new plan is usable: after payment the plan waits for activation ("Chọn ngày kích hoạt" on `/my-memberships`), and from its start date Sắp tới shows the normal card and countdown and the scan marks Có mặt. Until then the card still says Tạm giữ. A plan of a lower level than the class does not lift it |
| TC-YEXP-06 | No-show counting for sessions while held | The roster submits without a mark for M and writes no row, so M is not counted absent; a late cancel while held is not a no-show |
| TC-YEXP-07 | M opens `/my-memberships` | The expired yoga plan shows **Mua gói mới** (no **Gia hạn gói**), which opens the yoga plans filtered to its level |

**Still open:** how long a hold may last. Today a held booking keeps its mat until the class ends, so a class can look
full because of held members who never come back. If that becomes a problem, add a deadline (e.g. release the mat after
N days on hold).

**Class opening requests (26/11/2026; rules GBR-128…130 in the SRS BR table, messages MSG-54…57 in the SRS message table; new table `YogaClassOpeningRequests`, also on the Drive ERD; migration `AddYogaClassOpeningRequest`):**
a Yoga Instructor asks the Manager to open a class; the Manager approves it by saving the create-class form already filled from the request, or rejects it with a reason. The instructor is notified either way.
- **Instructor, `/pt/yoga/class-requests`** (menu **Yêu cầu mở lớp Yoga**): the form has class name, class type, plan level (Cơ bản / Trung bình / Nâng cao), min/max members, minutes per session, start and end dates, sessions per week, the weekdays (T2…CN; exactly as many as sessions per week, the rest grey out), start time, preferred studio (or "Để quản lý chọn"), description and a note to the Manager. **Gửi yêu cầu** stays off until the day count is right and the studio holds the max members. Success: "Đã gửi yêu cầu mở lớp. Quản lý sẽ xem xét và thông báo kết quả cho bạn." (MSG-54). Every Manager gets a notification.
- **GBR-128 (submit):** the request is always for the signed-in instructor; start date at least 7 days away (`YOGA_REQUEST_START_TOO_SOON`); weekday count = sessions per week, no repeats (400 validation); preferred studio active (`YOGA_STUDIO_UNAVAILABLE`) and with at least max-members mats (`YOGA_STUDIO_TOO_SMALL`); at most 3 pending requests per instructor (409 `YOGA_REQUEST_PENDING_LIMIT`).
- "Yêu cầu của tôi" lists the instructor's requests, newest first, with **Chờ duyệt / Đã duyệt / Bị từ chối / Đã rút**. A pending one has **Rút yêu cầu**; a rejected one shows the reason.
- **Manager, `/manager/yoga` → tab Yêu cầu mở lớp (N pending)**: filter by status (Chờ duyệt by default). Each request shows instructor, type, level, members, minutes, dates, weekdays, time, studio and note.
  - **Duyệt & tạo lớp** switches to **Lớp & lịch học** with the create form filled from the request, an amber banner ("Đang duyệt yêu cầu #N của …", the wanted schedule, the note) and the registration deadline set to 23:59 the day before the start. The Manager can change any field, the instructor too. **Duyệt & tạo lớp** saves: the Draft class is created through the normal create-class checks and the request becomes Approved in one transaction (GBR-130; MSG-55). The **Buổi học** panel then opens with the requested weekdays, time and studio already picked: press **Tạo lịch**, then **Công bố** (GBR-77 still applies). **Hủy** leaves the request pending.
  - **Từ chối** opens a reason box; **Xác nhận từ chối** stays off until a reason is typed (GBR-129, `YOGA_REQUEST_REASON_REQUIRED`). The instructor's notification includes the reason (MSG-56).
  - A request already decided or withdrawn can't be approved, rejected or withdrawn again: 409 `YOGA_REQUEST_ALREADY_DECIDED`, "Yêu cầu này đã được xử lý. Hãy tải lại trang." (MSG-57). If the class form fails a check (e.g. start in the past) nothing is saved and the request stays pending.
- API: `GET /api/yoga/class-requests/options`, `GET …/mine`, `POST /api/yoga/class-requests`, `POST …/{id}/withdraw` (YogaInstructor); `GET /api/yoga/class-requests?status=Pending`, `POST …/{id}/approve` (body = the create-class `YogaClassRequest`), `POST …/{id}/reject` `{ "reason": "…" }` (Manager). Notification type `YogaClassRequest`.
- Try it: sign in as Trần Minh Anh (section 2), send a request for 2 buổi/tuần T3 + T5 at 06:30, studio A. Sign in as Manager, open the tab, **Duyệt & tạo lớp**, save, press **Tạo lịch**. Send a second request and reject it with a reason; the instructor sees it on the page and in notifications.
- Automated tests: `YogaClassOpeningTests` (unit), `YogaClassRequestPrefillTests` (client), `YogaClassOpeningPersistenceTests` (integration).
- **Shipped 27/11/2026** in the PR after #23, together with `AddExerciseDefaultMachine` (the model snapshot contains both migrations). The migration is already applied to the local VfmsDb (empty table).

**Instructor unavailable (what exists today, 26/11/2026):** only the Manager can react, on `/manager/yoga`: cancel one session (booked members are notified), set a substitute trainer for one session (**HLV thay**; allowed even within 7 days), move a session (members notified), or cancel the whole class. There is no instructor leave request, no paused class status, no substitute for a date range and no make-up session yet, and members are not told when only the trainer of a session changes. Demo data for this: see "Instructor can't teach" in section 2.

**Class reviews (29/11/2026; GBR-148, MSG-63, UC-91, not yet in the SRS; new table `YogaClassReviews`, migration `AddYogaClassReview`):**
- **Who can review:** a Member marked **Có mặt** at least once at a session of the class. A **Vắng** / no-show or a held booking does not count. One review per member per class: 1–5 stars and a comment, both required (comment at most 500 characters; empty refused with "Hãy nhập nhận xét." `YOGA_REVIEW_COMMENT_REQUIRED`; banned words refused with `CONTENT_BANNED_WORD`). The member can edit or delete it, then write a new one.
- **Class page `/yoga/classes/{id}`** (anyone can read it, no sign-in): class info, status (**Đã kết thúc** once the last non-cancelled session is over), average stars, the next 5 sessions with **Đặt chỗ trên thời khóa biểu** while it can be booked, and every review, newest first. A Draft class is "Không tìm thấy lớp yoga." (404); cancelled and completed classes still open.
  - A Member who attended sees **Viết đánh giá** (or **Sửa** / **Xóa** on their own review, outlined in red). Stars are radio buttons (keyboard: Tab, arrows). Saving shows "Cảm ơn bạn đã đánh giá lớp." or "Đã lưu đánh giá."; **Xóa** asks **Xác nhận xóa**.
  - A Member who has not attended sees "Bạn có thể đánh giá lớp yoga sau khi đã tham gia ít nhất một buổi học." (MSG-63). Signed out: **Đăng nhập** to review.
- **Timetable `/yoga/schedule`:** the class name links to its page; a class with reviews shows ★ 4.5 (2 đánh giá) under the name.
- **`/yoga/my-bookings` → Đã qua:** a session marked **Có mặt** has an **Đánh giá lớp** link to the class page.
- **Manager / Staff, `/manager/feedback` (or `/staff/feedback`):** the existing customer feedback page now has a **Loại** filter: **Gói tập & phòng gym** (thangtd's package and gym reviews, unchanged) or **Lớp yoga**. Lớp yoga lists every yoga class review, newest first, with member, class (links to the class page), date, stars and comment; **Tìm kiếm** matches the comment, class name or member name, and **Số sao** filters by stars. It is read-only, like package reviews apart from their reply: no reply and no delete (the Manager can't delete package reviews either). API `GET /api/yoga/reviews?search=&rating=&page=&pageSize=` (Manager, Staff).
- **Completed phase:** an Open/Full class whose sessions are all over now shows **Đã kết thúc** on `/manager/yoga` (it used to say Đang diễn ra).
- API: `GET /api/yoga/classes/{id}/details` (anonymous; a signed-in Member also gets `myReview`, `canReview`, `reviewHint`), `PUT /api/yoga/classes/{id}/my-review` `{ "rating": 5, "comment": "…" }` (Member; 201 new, 200 edited; 403 `YOGA_REVIEW_ATTENDANCE_REQUIRED`), `DELETE …/my-review` (Member; 404 `YOGA_REVIEW_NOT_FOUND`). `GET /api/yoga/schedule` now carries `averageRating` and `reviewCount`.
- Demo data (local only, made through the API): member@test.vn reviewed **Hatha Morning** (attended 12/11 and 16/11), demo3@example.com reviewed **Hatha Sáng Cuối Tháng** (class 16, attended 3 sessions). Try a member who never attended Hatha Morning to see MSG-63.
- Automated tests: `YogaClassReviewTests` (unit), `YogaTests.ScheduleShowsTheClassAverageRatingOnlyForReviewedClasses`, `YogaPersistenceTests.ReviewIsUniquePerMemberAndClassAndCanBeWrittenAgainAfterDelete` (integration).

**Reopen a completed class (29/11/2026; GBR-149, MSG-64, not yet in the SRS; new column `YogaClasses.OriginalClassId`, migration `AddYogaClassReopen`):**
- A class is finished when it is stored **Completed** (class 16, Hatha Sáng Cuối Tháng) or is Open/Full with every non-cancelled session over (Hatha Morning). Only the newest run that was not cancelled can be reopened.
- **Manager, `/manager/yoga` → Lớp & lịch học:** a finished class has **Mở lại lớp**. It fills the create form with the same name, type, level, instructor, members and minutes, a start date 8 days from today, the same length and a deadline of 23:59 the day before, under a blue banner. Change the dates if needed, then **Tạo đợt mới**: a new **Draft** run is created through the normal create rules (instructor active, start not in the past). The **Buổi học** panel opens: **Tạo lịch**, then **Công bố** (GBR-77, 7 days' notice). **Hủy** creates nothing.
- The old run, its bookings and its attendance are not changed. After a reopen, the old run no longer shows **Mở lại lớp**; the new run shows it once it is finished too.
- **Reviews are shared by all runs.** They are stored against the first run: the class page of any run shows every review, the timetable stars of the new run include them, and a member who attended any run can review. A member who reviewed run 1 edits that same review from run 2 (one review per member per class).
- Refused: a class still running, a Draft or a Cancelled class (409 `YOGA_CLASS_NOT_FINISHED`, "Chỉ mở lại được lớp đã kết thúc…"); a run that already has a newer run (409 `YOGA_CLASS_ALREADY_REOPENED`, "Lớp này đã được mở lại. Hãy dùng đợt mới nhất trong danh sách lớp.", MSG-64).
- API: `POST /api/yoga/classes/{id}/reopen` (Manager), body = the create-class `YogaClassRequest`. `GET /api/yoga/classes` now carries `originalClassId` and `canReopen`.
- Checked 29/11 on the local database through the API: Hatha Morning (1) and Hatha Sáng Cuối Tháng (16) have `canReopen`; Zen Weekend (4, in progress) is refused with `YOGA_CLASS_NOT_FINISHED`. No class was reopened, so the local data is unchanged.
- Known gap: the class page of an old run does not link to the newer run.
- Automated tests: `YogaTests.FinishedClassIsReopenedAsADraftLinkedToTheFirstRun`, `…ClassStillRunningOrCancelledCannotBeReopened`, `…OnlyTheNewestRunCanBeReopenedAndEveryRunPointsAtTheFirst`, two lineage tests in `YogaClassReviewTests`, and the lineage part of `YogaPersistenceTests.ReviewIsUniquePerMemberAndClassAndCanBeWrittenAgainAfterDelete`, and `YogaPersistenceTests.CompletedClassIsReopenedAsALinkedDraftOnce` (reopen on a real database).

**Session rules for a running class (29/11/2026; GBR-150, GBR-151, MSG-65, MSG-66, not yet in the SRS; new column `YogaClassSchedules.CancellationReason`, migration `AddYogaSessionCancelReason`):**
- **Weekdays locked (GBR-150):** on `/manager/yoga` → **Buổi học** of a class that is **Đang diễn ra** (e.g. Zen Weekend, class 4), the **Thứ trong tuần** buttons and **Tạo lịch** are disabled under a blue note "Lớp đang diễn ra nên không đổi được thứ học trong tuần…". Change single sessions with **Sửa** / **Hủy** in the table. The API refuses `POST /api/yoga/classes/{id}/sessions/weekly` with 409 `YOGA_CLASS_IN_PROGRESS` (MSG-66). Draft classes and published classes that have not started yet are unchanged.
- **Cancel an edit:** after **Sửa** on a session, a **Hủy thay đổi** button sits next to **Lưu buổi**; it closes the edit without saving and brings the weekday form back. The studio, class type and draft-class forms have the same **Hủy thay đổi** button next to **Lưu** while editing.
- **Cancel a session needs a reason (GBR-151):** **Hủy** on a session row opens a red form under the row. **Xác nhận hủy buổi** stays off until a reason is typed (max 500 characters); **Thôi** closes it. The reason is saved on the session, shown under its status ("Lý do: …"), written to the audit log, and sent with the notification ("… đã bị phòng tập hủy. Lý do: …") to the booked members and to the instructor teaching that session (the substitute if there is one, otherwise the class instructor). API: `POST /api/yoga/sessions/{id}/cancel` now takes the body `{ "reason": "…" }`; no or a blank reason → 400 `YOGA_SESSION_REASON_REQUIRED` ("Hãy nhập lý do hủy buổi học.", MSG-65); over 500 → 400 `YOGA_SESSION_REASON_TOO_LONG`.
- Checked 29/11 on the local database through the API: weekly on class 4 → 409 `YOGA_CLASS_IN_PROGRESS`; cancelling session 29 with no or a blank reason → 400 `YOGA_SESSION_REASON_REQUIRED`. Nothing was cancelled.
- Automated tests: `YogaTests.CancellingSessionKeepsEnrolmentsAndNotifiesEnrolledMembers` (reason saved and in the message), `…CancellingSessionNeedsAReason` (3 cases), `…WeeklySessionsAreRefusedOnceThePublishedClassHasStarted`.

**Known limits of yoga plan levels:**

- The plans page `/membership-plans` lists from `api/packages`, which hides yoga plans without a level but does not check that a class the plan covers can be booked (it never checked bookable classes, even before levels). Such a plan shows there but is refused at checkout with `PLAN_NOT_PURCHASABLE`. The home page catalog and the details page do apply the full rule.
- The "N lớp cùng giờ" chip appears only for classes with the same start time; classes that overlap but start at different times sit in different rows.


**Book (Member, on `/yoga/schedule`):**
- Each session shows **Đặt chỗ**, or **Đăng ký hàng chờ** when the class is full, when your yoga plan's level covers the class (see "Yoga plan levels" above for the other cases).
- A booking is **per class**: one booking holds the mat for every session of that class. Pick a mat or leave it to the system.
- For a signed-in Member, sessions of a class they already booked or are waitlisted for are tinted red and show **Đã đặt · thảm N** or **Đang chờ · #N**, with a link to `/yoga/my-bookings` instead of a booking button (GBR-79: one booking per class). The API refuses a second booking anyway (`ALREADY_BOOKED`).
- There is no time-clash check between different classes; only the same class is refused.
- To test the waitlist, use a class with maxParticipants 1 and a second member.
- **Waitlist (GBR-82, GBR-147, 29/11/2026):** when a booked member cancels while registration is open, the first waiting member who can take the seat (in the order they joined; skipped if they already have a booking, have no covering plan, are on hold or are suspended for no-shows) is booked into it automatically, on the freed mat, and gets the notification "Bạn đã có chỗ trong lớp yoga" (MSG-60). They no longer need to book again. Members can't cancel after the deadline, so seats only free up before it. At the deadline, a class that goes ahead closes its waitlist: the remaining members become Expired and get "Danh sách chờ lớp yoga đã đóng" (MSG-61).

**Cancel (Member, on `/yoga/my-bookings`):**
- Only until the class registration deadline (GBR-83). After it the card shows "Lớp đã hết hạn đăng ký nên không thể hủy đặt chỗ." instead of **Hủy đặt chỗ**, and the API refuses with 409 `YOGA_CANCEL_REGISTRATION_CLOSED` (MSG-62); a missed lesson is just marked absent by the instructor.
- More than 2 hours before the next session it cancels after one confirm.
- Within 2 hours a warning explains it counts as a no-show (3 in 30 days suspend booking for 7 days). **Giữ chỗ** keeps it; **Vẫn hủy** cancels.
- A suspended member: sign in as demo2@example.com (banned until 04/12/2026 08:00, see section 2) and try to book any class.

**Attendance (YogaInstructor on `/pt/yoga`, Staff on `/staff/yoga`):**
- Mark each member **Có mặt** or **Vắng**; **Gửi danh sách** stays off until everyone is marked. After submitting, the roster is locked.
- **Quét mã QR** opens the camera and marks the member whose `/my-qr` code is shown.
- Attendance opens 30 minutes before the start. A submit more than 30 minutes after the start is flagged "trễ"; the Manager sees it on the class's sessions.

To make a session "now" for attendance tests (the API needs 7+ days' notice for sessions of a published class):
```sql
-- gym local time (UTC+7); change the date and times
INSERT YogaClassSchedules (YogaClassId, YogaStudioId, ScheduledDate, StartTime, EndTime, ScheduleStatus, CreatedAt, UpdatedAt, IsDeleted, InstructorUserId)
SELECT YogaClassId, YogaStudioId, CAST(GETDATE() AS date), '21:00', '22:00', ScheduleStatus, SYSUTCDATETIME(), SYSUTCDATETIME(), 0, InstructorUserId
FROM YogaClassSchedules WHERE Id = 1;
```
The roster only lists bookings made before the session starts.

## 6. Dashboards and home page: real data only

The demo lists that were written into the pages are gone. Each figure loads on its own; if one module fails, its card shows "—" and a short error, the others still show.

| Page | Shows | From |
|------|-------|------|
| Home, **CÁC LỚP HỌC NỔI BẬT** | Up to 4 real yoga classes of the next 4 weeks (open ones first), with the status pill, type, minutes, sessions per week and difficulty; each card opens `/yoga/schedule` on the week of that class's first session, with the class outlined. Classes have no photo field yet, so the 4 old photos are reused in turn. | `GET /api/yoga/schedule` |
| `/staff/dashboard` | People inside now and today's check-ins; equipment issues waiting (Reported); open consultations; the 8 latest check-ins not checked out (an older one shows its date). Quick actions open the real pages. | `api/check-ins/active`, `api/equipment-issues?status=Reported`, `api/consultations?status=Open` |
| `/manager/dashboard` | Revenue and active memberships from the **newest generated business report** (none yet: "—" and a hint to make one); waiting freeze reviews plus submitted purchase proposals; the 5 newest trainer feedback items waiting for review. | `api/business-reports`, `api/manager/membership-freeze-requests`, `api/purchase-proposals?status=Submitted`, `api/feedback/manager?status=Pending` |
| `/admin/dashboard` | Staff accounts, locked accounts, audit entries since midnight; the 8 latest audit entries. | `api/admin/users`, `api/admin/audit-logs` |

The dashboards (and `/staff/membership-cash-receipt`, `/manager/competitions`) no longer show the "BẢN XEM TRƯỚC" banner.

Try it: as Staff, check a member in on `/staff/check-ins`, then open `/staff/dashboard`: the count and the table include them. As Manager, generate a report for a past day on `/manager/business-reports`, then open `/manager/dashboard`.

## 7. Trainer roles (database)

The `TrainerRoles` table from the updated ERD (*VFMS Erd v2 - TrainerRole* on Drive) is in main since PR #15. The migration `AddTrainerRoles` runs by itself the next time the API starts, so there is nothing to run by hand. No screen changes, and the login roles are still `PT` and `YogaInstructor`.

Check it in SQL after starting the API once:
```sql
-- Two rows: PT -> PT, Yoga -> YogaInstructor
SELECT t.Id, t.RoleName, r.RoleName AS LoginRole, t.IsActive
FROM TrainerRoles t JOIN ApplicationRoles r ON r.Id = t.RoleId;

-- Profiles that existed before the migration got a role: Yoga if the user is only a yoga instructor, otherwise PT
SELECT u.Email, tr.RoleName
FROM TrainerProfiles p
JOIN ApplicationUsers u ON u.UserId = p.PTUserId
LEFT JOIN TrainerRoles tr ON tr.Id = p.TrainerRoleId;
```
Every trainer application that existed before the migration is set to PT.

**Yoga messages are toasts (29/11/2026):** every yoga page shows the result of an action as the shared toast (green for success, red for a refused action, top of the screen, 5 seconds): booking and waitlist on `/yoga/schedule` (the dialog closes on success), cancelling on `/yoga/my-bookings`, saving or deleting a review on `/yoga/classes/{id}`, sending or withdrawing a class request on `/pt/yoga/class-requests`, submitting attendance and QR scans on the attendance page, and every save on `/manager/yoga`. A page that fails to load still shows its error in the page, and form checks (stars, comment, studio size, weekdays) stay next to the form.

## 8. Language and text limits

**Yoga messages (23/11/2026).** On the yoga pages (Yoga Management, timetable, my yoga bookings, sessions, attendance, assigned classes, the class cards), success and error messages have no box or background: a green tick icon with green text, or a red warning icon with red text. To see one, book a class on `/yoga/schedule`, or stop the API and reload the timetable. Teammates' pages keep the shared `Alerts` and toast styles. Clicking a class name in **Lịch yoga của tôi** opens the timetable on the week of its next session, with the class outlined.

**Vietnamese (23/11/2026).** Every message the API sends to the check-in, kiosk, FaceID, yoga and workout plan screens is in Vietnamese, and so are the validation messages of those forms. Error codes (`ALREADY_CHECKED_IN`, `MAT_TAKEN`, …) are unchanged. Teammates' modules are not translated.

Try it: book a mat someone else just took, cancel a yoga booking less than 2 hours before class, or save a yoga class with an end date before the start date. Each message is in Vietnamese.

**Longest text each field accepts** (the API refuses longer text with "Tối đa N ký tự."):

| Field | Max characters |
|-------|----------------|
| Yoga class description | 1000 |
| Yoga class type description | 500 |
| Yoga class name | 256 |
| Yoga studio name | 200 |
| Yoga class type name | 100 |
| Yoga class image URL | 500 |
| Workout survey: health conditions | 500 |
| Workout plan: exercise note | 500 |

## 9. Known gaps

- **One integration test from dev/viehai fails on SQLite.** `MembershipPurchaseApiTests.InvoicePdfPreservesMaximumPersistedDecimalPrecisionWithLongHistoricalItemName` comes from dev/viehai (commit 0642777, invoice PDF export) and tests that feature at the largest `decimal(18,2)` amount. The test's own SQLite database can't hold that many digits (`9999999999999999.99` comes back as `10000000000000000`), so it fails on main too. It isn't caused by this branch. To run the rest without it:
  ```powershell
  dotnet test tests/VFMS.IntegrationTests --filter "FullyQualifiedName!~InvoicePdfPreservesMaximumPersistedDecimalPrecision"
  ```

- **Two teammates' integration tests still fail (26/11/2026, after merging main into this branch).** Main's latest changes fixed most of the phone-number failures from 23/11 and the duplicate user-role failure. These two are left to their owners:
  - `ConsultationPersistenceTests`: a duplicate phone number (`UNIQUE constraint failed: ApplicationUsers.PhoneNumber`).
  - `InvoicePdfPreservesMaximumPersistedDecimalPrecision…`: SQLite decimal precision, see above.

  Expected result now (26/11/2026, with the class opening requests):
  - Unit: 808 pass.
  - Client: 604 pass.
  - Integration: 696 pass, 2 fail, 51 skipped. `WalkInCustomerOnboardingApiTests` (teammate's concurrency tests) failed once on 26/11 while Visual Studio was running and passed on rerun.
- **PR #23 was merged on 26/11/2026:** https://github.com/viehai/SEP490_G144_VFMS/pull/23 (machine per exercise, Manager exercise page `/manager/exercises`, yoga plan hold, Gemini backup model; no migration). **The next PR (27/11/2026)** adds the exercise default machine (migration `AddExerciseDefaultMachine`: nullable `Exercises.EquipmentId`, FK to Equipments, set null on delete) and yoga class opening requests (migration `AddYogaClassOpeningRequest`). PR #21 (yoga plan levels, migration `YogaPlanLevelReplacesClassType`) was merged on 24/11/2026.

- **Yoga plans can't be renewed yet.** Renewal (`/my-memberships` → gia hạn) still only covers gym plans, so a yoga member buys a new yoga plan instead; it starts after the current one ends.
- **Old SQL yoga parts removed (20/11/2026).** Before yoga plans existed, a YOGA part was added by SQL to the gym package "Gym 1 Month", so its buyers (the member and the three demo members) also got a yoga membership. That part and those 4 yoga memberships are now soft-deleted (`IsDeleted = 1`, by SQL, because no API removes a membership); nothing used them. The 4 accounts bought "Yoga 1 Tháng" through the real flow instead, so `/my-memberships` shows one Gym card and one Yoga card.
- **The yoga instructor account was made by SQL.** `yoga@test.vn` (Trần Minh Anh) was created by SQL before any screen could make one, and every local class and session points to it, so it stays. Hiring a yoga trainer through recruitment still gives the PT role, not YogaInstructor (left as is: changing it touches the recruitment module and database). Without SQL, an Admin can make one with `POST /api/admin/users/staff` (role `YogaInstructor`) or add the role with `PUT /api/admin/users/{userId}/roles`; there is no Admin user page in the client for this yet.
- **Trainer roles are only in the database so far.** Profiles and applications created after the migration get no trainer role (`TrainerRoleId` is NULL) until `TrainerService` sets it, and merging `PT` and `YogaInstructor` into one `Trainer` login role is not done. Both belong to the trainer module owner.
- **Still showing written-in demo content (not changed here):** the PT dashboard `/pt/dashboard` (PT module, another team member), the home page equipment showcase (static), and the template pages Weather and Counter with their menu links.
- **Business reports made while testing.** On 20/11/2026 two business reports were generated on the local database to check the Manager dashboard: Monthly 2026-10 (empty) and Daily 2026-11-16. The dashboard shows the newest one.
- **A shared QR screenshot works all day (25/11/2026, by request).** The QR code now lasts until 24:00 and can be scanned many times, so a photo of it passed to someone else also works for the rest of the day (before, a code lasted 2 minutes and worked once). The member can stop it with **Tạo mã mới**.
- **Phones can't open localhost.** To test QR with a phone, photograph the code shown on the laptop.
