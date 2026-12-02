# PVS Quiz powered by IQ Explore: prompt for the IQ Explore codebase

This file is two things:

1. **The prompt** to paste into Claude Code (or another coding agent) opened in the **IQ Explore** repository. It is
   everything between the two `=====` lines below.
2. **The contract** the PVS API already follows (`Backend/PadmashaliVidyaSetu.Api/Services/Quiz/IqExploreClient.cs`).
   If IQ Explore changes a path, field or error code, the PVS client must be changed to match.

After IQ Explore is built, give PVS two settings (Azure App Service of the PVS API):
`IqExplore__BaseUrl` (e.g. `https://api.iqexplore.in/`) and `IqExplore__ApiKey` (the partner key for PVS).

---

```text
=====================================================================================================================
PROMPT FOR THE IQ EXPLORE CODEBASE
=====================================================================================================================

You are working in the IQ Explore codebase (my own product). Build the "PVS Quiz" partner integration described
below. First explore the codebase (users, roles, contests, contest participants, quiz attempts, question selection,
timers, device checks, analytics, admin pages, database access) and give me a short plan that maps each requirement
to the real tables, classes and pages. Wait for my OK before writing code.

----------------------------------------------------------------------------------------------- 1. Background
Padmashali Vidya Sethu (PVS) is a community app (Flutter app + .NET API). One PVS login (a mobile number) can hold
several family members; each member has their own PVS registration ID, e.g. PVS-01-0001 (format PVS-NN-NNNN).
PVS runs quiz events: members register in the PVS app, and at the scheduled time they play the quiz, which is
powered by IQ Explore.

Decisions already made:
  * Every PVS member who plays is a SEPARATE IQ Explore user, with their OWN mobile number. Family members who
    share a phone number must use different mobile numbers to play (PVS enforces this and verifies the number
    with an OTP before it is sent to IQ Explore). So: one IQ Explore user = one mobile number = one PVS ID.
  * When a PVS member starts their first quiz, PVS calls IQ Explore, which finds the user with that mobile number
    or creates one, and records the member's PVS registration ID on that user ("PVS reference ID").
  * The quiz is LIVE: everyone in a contest starts at the same time. Each person plays on their own phone.
  * PVS Quiz scores and activity are kept SEPARATE from normal IQ Explore activity (own activity type
    "PVS Quiz"; they never count toward normal leaderboards, streaks, boosters, XP, daily challenges or ranks).
  * The IQ Explore admin Analytics page shows the number of users added from PVS and the PVS Quiz activity counts.
  * PVS never writes to IQ Explore tables. Everything goes through the partner API below (server to server).

The database is shared: IQ Explore's tables and PVS's tables are in the same database (IQExploreDB_Live; the
test database is IQExploreDB_dev_02). Every PVS object is named PVS_* and is owned by PVS deployment scripts:
  * never create, alter or write any PVS_* object, and do not use the PVS_ prefix for new IQ Explore objects;
  * name new IQ Explore objects clearly, e.g. Partner_*, User_ExternalIdentities, PvsQuiz_*.

What I know of the IQ Explore schema (check the real names in the code):
  * Users: UserID, full_name, mobile nvarchar(30) NOT NULL (unique; mostly "+91XXXXXXXXXX", a few stored as 10
    digits), email nvarchar(240) NOT NULL (unique), password_hash NOT NULL, IsMobileVerified, IsMinor,
    ParentMobile, ParentEmail, IsParentApproved, ParentApprovedDate, UserRoleID, UserGroupID, UserCode,
    IsTermsAccepted / IsPrivacyPolicyAccepted (+ dates), created_at, streak / booster columns.
  * Roles include "IQ Contest Participant".
  * Contests, ContestParticipants (UserId, Score), ContestSettings (ShuffleQuestions, ShuffleOptions, JoinPolicy,
    MaxParticipants, TimerSeconds), quiz_attempts (userid, Device_UUID), UserDevices, Activity_Security_Event,
    questions (about 494,000).

----------------------------------------------------------------------------------------------- 2. Data
Add (names are suggestions):
  * User_ExternalIdentities: UserID, Provider ('PVS'), ExternalId (the PVS registration ID, char(11)),
    DateOfBirth (as sent by PVS), LinkedDate, UnlinkedDate (null = active), CreatedByPartner (bit: 1 = created by
    this integration, 0 = an existing IQ Explore user was linked).
    Unique (Provider, ExternalId) among active links, and unique (Provider, UserID) among active links.
  * A "PVS contest" flag / partner on Contests (only flagged contests are visible to the partner API), and a unique
    contest code PVS can type (letters, digits, - and _, at most 40 characters, e.g. PVSQ26-JUNIOR).
  * PVS Quiz activity: either a separate attempts table or an activity-type column, so PVS Quiz attempts and scores
    can be counted and excluded separately. Store per attempt: user, contest, PVS ID, PVS event registration number
    and group name (from the session request), started, submitted, score, max score, correct answers, total
    questions, time taken, device.
  * PartnerApiKeys: partner code ('PVS'), key hash (never the key itself), created, revoked. Support two active keys
    at once so the key can be rotated without downtime.
  * Launch tokens: token hash, user, contest, expires (2 minutes), used date. Single use.
  * A log of partner API calls (time, endpoint, PVS ID, result code; mobile numbers masked).

Database changes for Live must be delivered as an idempotent SQL script that I run myself (SSMS), tested on
IQExploreDB_dev_02 first. Do not change the Live database directly, and do not create new local databases.

----------------------------------------------------------------------------------------------- 3. Partner API
Base path: /api/partner/v1/  -  HTTPS only, JSON, camelCase.
Authentication: header  X-Api-Key: <key>  (compare the hash in constant time; 401 when missing or wrong).
Rate-limit per key. Errors are always   { "code": "UPPER_SNAKE_CODE", "message": "readable text" }
with a fitting HTTP status. PVS relies on these exact paths, fields and codes.

Mobile numbers are sent in E.164 ("+919876543210", "+971501234567"). Match existing users on the normalised
number (for India compare "+91" + last 10 digits, so "9876543210" and "+919876543210" are the same user).
Store new users' numbers in IQ Explore's usual format ("+91XXXXXXXXXX").

(1) PUT users/{pvsReferenceId}  -  find or create the member's IQ Explore user
    Request:
      { "fullName": "Sumana Shettigar", "mobileNumber": "+919876543210", "email": "x@y.com" or null,
        "dateOfBirth": "2012-08-15", "gender": "Female", "isMinor": true,
        "guardianMobileNumber": "+919812345678" or null,   (minors: the parent who registered them in PVS)
        "temple": "Barkur" or null }
    Logic, in this order:
      a. An active link for this PVS ID exists -> return that user (update the display name if it changed; never
         change the user's mobile number here). If the stored DateOfBirth differs from the request, answer
         409 PVS_ID_CHANGED (the PVS ID may have been reused after a data reset).
      b. A user with this mobile number exists:
           - it is staff / an admin / any role that must not play partner contests -> 409 MOBILE_NOT_ALLOWED;
           - it already has an active PVS link to another PVS ID -> 409 MOBILE_LINKED_TO_ANOTHER_PVS_ID;
           - otherwise link it (CreatedByPartner = 0) and return it. The person keeps their normal IQ Explore
             activity; PVS Quiz activity is recorded separately.
      c. Otherwise create a new user: full name, mobile, IsMobileVerified = 1 (PVS verified it with an OTP),
         email = the given email if it is not used by another user, else a unique placeholder that can never
         receive mail (e.g. "pvs-01-0001@pvs.invalid"); an unusable random password hash (the person cannot sign
         in to IQ Explore directly unless they later reset the password); role "IQ Contest Participant";
         IsMinor / ParentMobile from the request; mark the guardian consent as given through PVS (PVS records
         the guardian's consent at registration); UserCode as usual; source "PVS" (CreatedByPartner = 1).
         Ask me how to record terms / privacy acceptance for partner-created users before you build it.
    Response 200:
      { "userId": 12345, "userCode": "IQ12345", "mobileNumber": "+919876543210",
        "created": true, "linkedExisting": false }
    Make it idempotent and safe under two calls at the same moment (unique constraints + retry).

(2) DELETE users/{pvsReferenceId}  -  unlink (204)
    Ends the active link (UnlinkedDate). Keeps the user and their PVS Quiz history. Also add an admin action
    "Unlink all PVS users" for when PVS resets its test data (PVS IDs then start again at PVS-xx-0001).

(3) GET contests/{contestCode}  -  a PVS contest
    Response 200: { "contestCode": "PVSQ26-JUNIOR", "title": "...", "startsAt": "2026-12-20T10:00:00+05:30",
                    "endsAt": "2026-12-20T10:30:00+05:30", "status": "Scheduled" | "Live" | "Ended" }
    404 CONTEST_NOT_FOUND for unknown codes and for contests not flagged for PVS.
    PVS checks before publishing a quiz event that the contest starts exactly at the PVS start time and ends
    after the last time members may start.

(4) POST contests/{contestCode}/sessions  -  a single-use link that opens the quiz for one member
    Request:  { "pvsReferenceId": "PVS-01-0002", "eventRegistrationNumber": "QUIZ26-0003", "groupName": "Juniors" }
    Checks:   404 CONTEST_NOT_FOUND; 409 USER_NOT_FOUND (no active link for the PVS ID);
              409 CONTEST_NOT_STARTED (before startsAt); 409 CONTEST_ENDED (after the join window / endsAt);
              409 ALREADY_SUBMITTED (one attempt per user and contest); 409 CONTEST_FULL.
    Adds the user to the contest's participants if needed (no separate join step), then returns
      { "playUrl": "https://<iq explore web>/play/pvs?token=<random>", "expiresAt": "<ISO 8601, +2 minutes>" }
    Token: at least 32 random bytes, stored hashed, valid 2 minutes, single use, bound to user + contest.
    If the member already started and lost the screen (app closed, network), a new session RESUMES the same attempt
    with the remaining time; it never restarts the timer or gives new questions. Opening a new session ends any
    other open session of that attempt (so one user cannot play on two devices at once).

(5) GET contests/{contestCode}/results  -  scores of PVS members (after the contest ends)
    409 RESULTS_NOT_READY before the contest has ended.
    Response 200: { "contestCode": "...", "status": "Ended",
      "results": [ { "pvsReferenceId": "PVS-01-0002", "score": 18, "maxScore": 20, "correctAnswers": 18,
                     "totalQuestions": 20, "timeTakenSeconds": 240, "submittedAt": "<ISO 8601>", "rank": 1 } ] }
    Rank: score high to low, then time taken low to high, then submitted earlier; equal on all three = same rank.

----------------------------------------------------------------------------------------------- 4. Play page
/play/pvs?token=...  (mobile-first web page; PVS opens it in an in-app browser tab, or a new tab on the web)
  * Exchanges the token for a short-lived session for that user and contest only (HttpOnly, Secure cookie);
    no IQ Explore sign-in screen, no menus or links to the rest of IQ Explore. Invalid / used / expired token:
    a clear message "This link has expired. Go back to the PVS app and tap Start quiz again."
  * Shows the contest title, the member's name and PVS ID, and "Powered by IQ Explore".
  * Live mode: everyone starts at startsAt. If someone opens it a few seconds early, show a countdown.
  * Same question set for everyone in the contest, in a different order per user, with the options shuffled per
    user (use ContestSettings ShuffleQuestions / ShuffleOptions). Per-question timer; no going back; each answer is
    saved on the server when given; the server enforces the timing (a late answer counts as not answered).
  * No correct answers, score or leaderboard during the contest. At the end: "Submitted. Results will be announced
    after the quiz ends." After endsAt the page may show the member's own score.
  * Relax the usual device checks for PVS sessions where they would block several family members playing on
    separate phones at once, but keep the one-session-per-attempt rule and record security events as usual.
  * Works on small Android phones and iPhones (portrait), slow networks (retry saving answers), Kannada and English
    question text if the question bank has them.

----------------------------------------------------------------------------------------------- 5. Keep PVS Quiz separate
  * PVS Quiz attempts / scores never count toward normal IQ Explore leaderboards, ranks, streaks, boosters, XP,
    daily challenges, rewards or the user's normal statistics, and normal activity never shows in PVS results.
  * In the user's own history, show PVS Quiz attempts in their own "PVS Quiz" section (if users can see history).

----------------------------------------------------------------------------------------------- 6. Admin
  * Contest setup: a "PVS contest" option with the contest code, start / end time, question set (from the bank,
    by class or age group), number of questions, per-question timer, shuffle settings, max participants.
  * Analytics page, new "PVS" section (with a date-range filter, default last 30 days, and CSV export):
      - Users from PVS: total linked; created by PVS vs existing IQ Explore users linked; added in the period;
        a chart of users added per day; minors vs adults.
      - PVS Quiz activity: sessions started, attempts started, attempts completed (submitted), completion rate,
        unique players, average score, a chart of attempts per day.
      - Per PVS contest: code, title, start time, participants, started, completed, average score, top score.
    Exclude PVS Quiz activity from the existing analytics figures, or show it as its own separate series.
  * Partner keys: create / revoke a PVS key (shown once when created), and list recent partner API calls.
  * "Unlink all PVS users" (see 3.2), asking for confirmation.

----------------------------------------------------------------------------------------------- 7. Security and privacy
  * HTTPS only; API key hashed; constant-time compare; rate limits; no secrets in logs or URLs except the
    single-use play token; mask mobile numbers in logs (+91******3210).
  * Keep only what PVS sends. Minors' data follows your existing minor / parent rules.
  * Audit: user created / linked / unlinked, session issued, attempt submitted.

----------------------------------------------------------------------------------------------- 8. Done when
  Automated tests cover at least:
  * PUT users: new user created; same PVS ID again returns the same user; an existing unlinked user with that
    mobile is linked (not duplicated); a mobile linked to another PVS ID gives MOBILE_LINKED_TO_ANOTHER_PVS_ID;
    staff numbers give MOBILE_NOT_ALLOWED; "9876543210" and "+919876543210" match; two calls at once make one user;
    a different date of birth for a linked PVS ID gives PVS_ID_CHANGED.
  * Sessions: not started / ended / already submitted / unknown user / unknown or non-PVS contest; token single use
    and expiry; resume keeps the remaining time and the same questions; a second session ends the first.
  * Results only after the end, with correct ranks; PVS attempts excluded from normal leaderboards and stats.
  * Analytics counts for a known set of test data.
  * 401 without / with a wrong key; revoked keys stop working.
  Then: the SQL script for Live (idempotent, tested on IQExploreDB_dev_02), the settings to give PVS (base URL and
  a PVS API key), and a short test plan for a real contest with two phones.
=====================================================================================================================
```
