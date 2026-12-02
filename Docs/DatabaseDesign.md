# Database Design

Engine: SQL Server 2019+ / Azure SQL. Schema source of truth: EF Core migrations
(`Backend/PadmashaliVidyaSetu.Api/Migrations`). Generated script: `Database/schema/`.

## Conventions

* **Every SQL object name starts with `PVS_`.** Entity configurations use plain names; `SqlObjectNaming.ApplyPvsNaming`
  (`Backend/PadmashaliVidyaSetu.Api/Data/SqlObjectNaming.cs`) adds the prefix to everything, including future tables:

  | Object | Pattern | Example |
  |--------|---------|---------|
  | Table | `PVS_{Table}` | `PVS_Members` |
  | Primary key | `PVS_PK_{Table}` | `PVS_PK_Members` |
  | Foreign key | `PVS_FK_{Table}_{PrincipalTable}_{Columns}` | `PVS_FK_Members_Temples_TempleId` |
  | Index (unique or not) | `PVS_IX_{Table}_{Columns}` | `PVS_IX_Accounts_MobileNumber` |
  | Check constraint | `PVS_CK_{Table}_{Rule}` | `PVS_CK_Members_RegistrationId` |
  | Default constraint | `PVS_DF_{Table}_{Column}` | `PVS_DF_Members_CreatedDate` |
  | Migrations history | `PVS_EFMigrationsHistory` (PK `PVS_PK_EFMigrationsHistory`) | |

  The integration test `DatabaseNamingTests` fails if any object in a migrated database lacks the prefix. Hand-written
  SQL must use the prefixed names (`dbo.PVS_Temples`). The table names below omit the prefix for readability.
* Every business table carries `CreatedDate`, `ModifiedDate`, `CreatedBy`, `ModifiedBy`, `IsActive`
  (stamped automatically in `AppDbContext.SaveChangesAsync`; actor = `account:{id}` or `system`).
* Dates are UTC `datetime2(3)`; date of birth is `date`. **Age is never stored.**
* No cascading deletes except owned children (member addresses/disabilities, account roles/tokens).
  Members are deactivated (`IsActive = 0`), not deleted.
* Master tables share one shape: `{Entity}Id`, `Name`, `Code` (unique, stable), `DisplayOrder`, audit columns,
  index on `(IsActive, DisplayOrder)`.

## Tables

### Master data (configurable lists)
`Temples` (`TempleId`, `TempleName` nvarchar(200) incl. place, `TempleCode` CHECK 2 digits), `Organisations` (`OrganisationName`, `OrganisationCode`),
`Genders`, `MemberStatuses`, `Classes` (+`Stage`), `EducationLevels`, `Courses`, `Branches`, `Boards`, `Universities`,
`CareerOptions`, `InterestAreas`, `Skills` (+`Category`: Technical/General/Creative), `Sports`, `Hobbies`,
`CompetitiveExams`, `AchievementTypes`, `DisabilityTypes` (+`IsUserSubmitted`), `CommunicationTopics`,
`CommunicationChannels`, `Roles`.

### Locations
`Countries` → `States` (+`PostalName`) → `Districts` (+`PostalName`, `Source`) → `Taluks` (+`PostalName`, `Source`);
`Cities` (`PinCode`, `DistrictId`, `TalukId?`, `Source`) — also the PIN-code cache. Unique: `(CountryId, Name)`,
`(StateId, Name)`, `(DistrictId, Name)`, `(PinCode, Name)`.

### Accounts & security
| Table | Notes |
|-------|-------|
| `Accounts` | `MobileNumber` E.164, unique, CHECK `+%`. |
| `AccountRoles` | Account ↔ Role (PK both). |
| `RefreshTokens` | SHA-256 hash only, unique; rotation chain via `ReplacedByTokenHash`. |
| `PhoneVerificationChallenges` | `ChallengeId` GUID, HMAC of the code, expiry, failed-attempt count, `VerifiedDate` (single use). Index `(MobileNumber, CreatedDate)` for rate limits. |

### Members
| Table | Notes |
|-------|-------|
| `Members` | **PK `RegistrationId` char(11)** CHECK `PVS-[0-9][0-9]-[0-9][0-9][0-9][0-9]`. FKs to Account, Gender, Temple, MemberStatus, Class?, HighestEducationLevel?, Organisation. CHECK: `ClassId` and `HighestEducationLevelId` not both set. Indexes for temple, status+class, organisation, DOB (age-group reports). |
| `MemberAddresses` | One `Permanent` + one `Current` per member (unique). Current is stored even when "same as permanent" (copied) so reports by current location work. CHECK `CountryRules`: India ⇒ 6-digit PIN, `DistrictId` and `TalukId` required; other countries ⇒ `DistrictId`, `TalukId`, `CityId` null and `PinCode` an optional postal code. |
| `MemberDisabilities` | Member ↔ DisabilityType. **Sensitive.** |
| `TempleRegistrationSequences` | Per-temple counter (0–9999) used by an atomic `MERGE … OUTPUT` to allocate `NNNN`. |

### Events
| Table | Notes |
|-------|-------|
| `Events` | Event members register for in the app (sports, drawing, quiz, ...). Unique `Code` (2–12 of A–Z, 0–9; start of the registration numbers), `EventDate`, `AgeAsOnDate` (ages for the groups are worked out on this date), `RegistrationOpensDate` ≤ `RegistrationClosesDate` (India dates, inclusive), `MaxGroupsPerMember` (1–50), `IsPublished` (draft when 0), `IsActive` (0 = cancelled), `LastRegistrationNumber` (0–9999, incremented with the row locked). Quiz events (powered by IQ Explore): `IsQuiz`, `QuizStartTime` < `QuizEndTime` (India time on `EventDate`; both null unless a quiz). |
| `EventGroups` | Age group of an event: `MinAge` ≤ `MaxAge` (0–120), optional `GenderId`, optional `Capacity`, `DisplayOrder`, `QuizContestCode` (quiz events: the group's IQ Explore contest). A group with registrations is hidden (`IsActive` 0), never deleted. |
| `EventRegistrations` | One per member and event (unique `EventId` + `RegistrationId`), unique `RegistrationNumber` (`CODE-NNNN`), `AgeOnAgeAsOnDate`, `RegisteredDate`; cancelling sets `IsActive` 0 and `CancelledDate` and keeps the number. |
| `EventRegistrationGroups` | Registration ↔ EventGroup (the groups chosen). |
| `IqExploreLinks` | Quiz events: the IQ Explore user each member plays as. PK `RegistrationId` (one per member), unique `MobileNumber` (one member per mobile number) and unique `IqExploreUserId`; `IqExploreUserCode`, `CreatedInIqExplore` (0 = an existing IQ Explore user was linked), `LinkedDate`. IQ Explore's own tables are never written by PVS (partner API only); scores stay in IQ Explore. |

### App content
| Table | Notes |
|-------|-------|
| `Announcements` | Posts on the app's home screen, written in the admin portal. `Kind` `announcement` (news from the Sangha) or `opportunity` with `Category` `scholarship` / `training` / `job` / `other` (null for announcements; CHECK `Kind`). `Title` (150), `Body` (2000, line breaks kept), optional `LinkUrl` (http/https). Members see it from `PublishDate` to `ExpiryDate` (India dates, inclusive; no expiry = until hidden; CHECK `ExpiryDate` >= `PublishDate`). `IsActive` 0 = hidden by an admin; rows are never deleted. |
| `PushNotifications` | Push notifications sent from the admin portal (history); also listed in the app for 30 days. |

### Compliance
`ConsentRecords` (immutable: type, policy version, granted, time, IP) and `AuditLogs` (append-only; no FK so rows survive
account deletion; never contains codes, tokens or sensitive personal data).

## ER summary

```
Accounts 1─* Members *─1 Temples / Genders / MemberStatuses / Organisations
                │  └─0..1 Classes | 0..1 EducationLevels
                ├─1..2 MemberAddresses *─0..1 Taluks *─1 Districts *─1 States *─1 Countries  (abroad: address ─ State directly)
                │                      └─0..1 Cities (PIN cache)
                ├─* MemberDisabilities *─1 DisabilityTypes
                ├─* ConsentRecords
                ├─0..1 IqExploreLinks  (quiz: the member's IQ Explore user)
                └─* EventRegistrations *─1 Events 1─* EventGroups
                        └─* EventRegistrationGroups *─1 EventGroups
Accounts 1─* AccountRoles *─1 Roles ;  Accounts 1─* RefreshTokens
Temples 1─1 TempleRegistrationSequences
```

## Future modules (planned tables)

Education (`MemberEducation`), Academic (`MemberAcademicRecords`, `AcademicAchievements` + secure document store),
Interests (`MemberInterestAreas`, `MemberSkills`, `MemberSports`, `MemberHobbies`), Career (`MemberCareerAspirations`,
`MemberCompetitiveExams`, `MemberHigherEducationPlans`), Employment (`MemberEmployment`, `JobSeekerProfiles`),
Communication (`CommunicationPreferences`, `CommunicationConsents`, `Notifications`). Each is keyed by
`RegistrationId` so a profile evolves from school to career without restructuring.
