# Requirements traceability

Every business rule (BR) and non-functional requirement (NFR) of the specification, with the code that implements it and
the tests that would fail without it. Checked in the S13e audit (2026-12-22). Test names are methods in `tests/`, unless
a file is given.

## Business rules

| Rule | Requirement | Implementation | Tests |
|---|---|---|---|
| BR-1 | Plausible ranges: SBP 60–260, DBP 30–160, pulse 30–220 | `Domain/Measurements/PlausibleRanges.cs`, `BloodPressure.cs`, `Pulse.cs`; check constraints in `ReadingConfiguration.cs`; `web/src/features/today` | `Create_SystolicOutsideRange_ReturnsSystolicError`, `Create_DiastolicOutsideRange_ReturnsDiastolicError`, `Pulse_OutsideRange_ReturnsError`, `CheckConstraint_RejectsAnImplausibleRow` |
| BR-2 | SBP above DBP | `BloodPressure.cs`; `CK_Reading_SystolicAboveDiastolic` | `Create_SystolicNotAboveDiastolic_ReturnsOrderingError`, `CheckConstraint_RejectsAnImplausibleRow` |
| BR-3 | One session per user, day and slot; at most 3 readings | `MeasurementDay.cs`, `MeasurementSession.cs` (`MaxReadings`); unique indexes on `(UserId, LocalDate)` and `(DayId, Slot)` | `RecordReading_SameSlotTwice_ReusesTheSession`, `RecordReading_ThirdReadingIsAccepted_FourthIsRejectedWithoutChange`, `Record_FourthReadingOfASession_IsAConflict`, `UniqueIndex_RejectsASecondRow`, `web/src/features/today/slotCard.test.tsx` |
| BR-4 | No future readings (5 min tolerance); past days allowed and flagged | `MeasurementDay.cs` (`ClockSkewTolerance`, `isBackfilled`) | `RecordReading_ExactlyAtSkewTolerance_IsAccepted`, `RecordReading_OneSecondBeyondSkewTolerance_IsRejectedAsFuture`, `RecordReading_ForAPastLocalDay_IsMarkedBackfilled`, `RecordReading_DayBoundaryUsesTheUserTimeZone_NotUtc` |
| BR-5 | Classification 130/80 and 135/85, thresholds per user, neutral labels | `BloodPressureClassifier.cs`, `ThresholdProfile.cs`; `005_fn_ProtocolWindow.sql`, `StatsQuery.cs`; labels in `ReportText.cs` and `web/src/i18n/pl.ts` | `Classify_DefaultThresholds_BoundaryValues`, `Classify_RespectsPerUserThresholds`, `ProtocolWindow_UsesTheUsersOwnThresholds`, `Summary_ClassifiesWithTheUsersOwnThresholds` |
| BR-6 | First protocol day excluded; completeness; "preliminary" below 12 readings | `005_fn_ProtocolWindow.sql` (7 days), `StatsQuery.cs` (30 days), `011_usp_GetDoctorReportData.sql` (report) | `Object_OnReferenceDataset_MatchesIndependentlyComputedValues`, `Summary_MatchesHandComputedValues`, `Summary_ThirtyDayAverage_StopsBeingPreliminaryAtTwelveIncludedReadings`, `Procedure_SummaryDaysClassesAndVariability_MatchArithmeticOverRawRows`, `PreliminaryData_IsMarked`, `web/src/features/history/history.test.tsx` |
| BR-7 | Critical alert from 180 or 110, with the doctor and 112 text | `CriticalThresholdDetector.cs`, `BloodPressureClassifier.IsCritical`, `AlertEmailTemplate.cs`, banner in `web/src/features/today` | `IsCritical_DefaultThresholds_BoundaryValues`, `Detect_UsesThePerUserCriticalThreshold`, `AlertEmail_Critical_CarriesTheCallTheDoctorAnd112Advice_InBothBodies`, `CriticalReading_ReachesTheUsersMailbox`, `web/e2e/critical-path.spec.ts` |
| BR-8 | Variability only from 6 days of data | `006_fn_VariabilityIndices.sql`; report section in `DoctorReportDocument.cs` | `Object_OnReferenceDataset_MatchesIndependentlyComputedValues`, `web/src/features/history/history.test.tsx` |
| BR-9 | Detectors declare their minimum data | `IAnomalyDetector.MinimumData`, `AnalysisService.cs`, `MlStreamDetector.cs` | `AnalyzeAsync_DetectorBelowItsMinimum_IsSkippedWithoutBeingCalled_BR9`, `Detect_FewerSessionsThanMinimum_ReportsInsufficientData_BR9`, `BothDetectorsDeclareInsufficientDataBelowTheTrainingWindow_BR9`, `Run_WithoutEnoughData_DoesNotReportTheSkippedDetectorAsEvaluated_BR9` |
| BR-10 | Morning–evening difference is descriptive, no threshold | `003_vw_DailyStats.sql`, `StatsQuery.cs`; no detector reads it | `Object_OnReferenceDataset_MatchesIndependentlyComputedValues`, `Summary_MatchesHandComputedValues` |
| BR-11 | Pulse pressure for session and day | `BloodPressure.PulsePressure`, `002_vw_SessionAverage.sql`, `003_vw_DailyStats.sql` | `PulsePressure_IsSystolicMinusDiastolic`, `Of_PulsePressureIsMeanSystolicMinusMeanDiastolic`, `Object_OnReferenceDataset_MatchesIndependentlyComputedValues` |
| BR-12 | Slot overdue after slot time plus grace, in local time | `GetDayHandler.cs`, `012_usp_GetMissingSlots.sql` | `Morning_WithoutSession_ChangesToOverdueOnlyAfterSlotPlusGrace`, `FindAsync_AtAnInstant_ReturnsExactlyTheOverdueSlots_OldestDeadlineFirst`, `FindAsync_OnDstChangeDays_PutsTheMorningDeadlineAtTheLocalWallClockTime` |
| BR-13 | The same finding never creates a second alert | `Alert.BuildDedupKey`, `AlertRepository.cs`, unique index `UX_Alert_DedupKey` | `Run_Twice_DoesNotDuplicateAlerts_BR13`, `EveryDetector_ProducesStableDedupKeysAndNoKeyTwiceInOneRun_BR13`, `AlertRepository_StoresTheSameFindingOnce`, `AlertStoredByAConcurrentAnalysis_IsSkipped_AndOnlyTheStoredOnesArePublished` |
| BR-14 | Edit and delete keep history and trigger a new analysis | `CorrectReadingHandler.cs`, `RemoveReadingHandler.cs`, `009_trg_Reading_Revision.sql`, `AnalysisEventListener.cs` | `CorrectAndRemove_KeepTheOldValuesInTheRevisionHistory`, `Listener_CorrectedAndRemoved_AlsoRunAnalysis`, `CorrectingTheReading_WithdrawsItsOpenAlert_AndCorrectingBackReopensTheSameOne`, `web/src/features/today/slotCard.test.tsx` |

## Non-functional requirements

| Requirement | Implementation | Evidence |
|---|---|---|
| NFR-ARCH: modular monolith, two processes, framework-free Domain | Project references; ADR 0001 | `Domain_AssemblyReferencesOnlyTheBaseClassLibrary`, `Application_TypesDoNotDependOnInfrastructureApiWorkerOrInfrastructureFrameworks`, `ApiAndWorker_DoNotReferenceEachOther` |
| NFR-REL: outbox, idempotent consumers | `OutboxBridgeInterceptor.cs`, `MessagingRegistration.cs`; ADR 0018 | `ConsumerDown_MessageWaitsOnTheBroker_AndIsDeliveredWhenItReturns`, `SameAlertMessageTwice_SendsOneEmail`, `ReportStep_Duplicate_SendsOneEmail`, `Render_RedeliveredAfterThePdfWasStored_ReturnsTheSamePdfInsteadOfFailing` |
| NFR-RES: 3 immediate retries, 1/5/15 min redelivery, `_error`, replay | `MessagingRegistration.UseBpResilience`, `RabbitMqDeadLetterReplayer.cs`; ADR 0020, 0021 | `FailingConsumer_RetriesWithTheConfiguredDelays_EndsInErrorQueue_AndReplayDelivers`, `Replay_ByAnAdmin_ReportsWhyNothingWasMoved` |
| NFR-PERF: write p95 < 200 ms, statistics p95 < 300 ms at 5 years | Indexed view, one batch per endpoint; ADR 0013, 0014 | `P95_StaysWithinThreeTimesTheTarget` (prints the real values; the assertion allows for slow CI machines), `UserFilteredQueries_NeverScanTheMeasurementTables`, `Request_UsesTheSameBoundedNumberOfCommands_For10And1000Sessions` |
| NFR-OBS: traces, metrics, logs, health checks | `Infrastructure/Observability`; ADR 0028 | Partly manual: one trace across Api, broker and Worker was checked by hand in S11 (`docs/observability.md`). Compose waits for `/health/ready` in the CI job `stack`. No automated test asserts trace propagation |
| NFR-TEST: unit, integration, architecture and harness tests; Domain ≥ 90 % | `tests/`, `web/src/**/*.test.tsx`; ADR 0030–0033 | CI gate, ADR 0034 |
| NFR-SEC: JWT, every query filtered by user, secrets from the environment, no health data in logs | See [security-review.md](security-review.md) | `EveryEndpointNotMarkedAnonymous_Answers401WithoutCredentials`, `OtherUser_SeesNothingOfTheOwnersDataInAnyReadEndpoint`, `InProduction_AnUnsafeTokenConfiguration_StopsTheHost`, `RecordAlertReportAndDownload_LogNoHealthDataNotesTokensOrAddresses` |
| NFR-I18N: Polish UI and report, UTC storage, local day | `web/src/i18n/pl.ts`, `ReportText.cs`, `UtcInstantConverter`, `TimeZoneIds` | `RecordReading_DayBoundaryUsesTheUserTimeZone_NotUtc`, `Handle_BackfillInsideADstGap_FallsForwardToAnExistingLocalTime`, `EveryPage_CarriesTheDisclaimerVerbatim` |
| NFR-OPS: one command starts everything, automatic migrations | `deploy/docker-compose.yml`; ADR 0029 | CI jobs `stack` and `e2e` |
| NFR-CI: build, tests, lint, images | `.github/workflows/ci.yml` | The workflow itself; checked with `actionlint`. The current version has not run on GitHub yet: `main` is not pushed |
| NFR-PRIV: synthetic data only, no values in logs | `RedactingSink.cs`, `docs/privacy.md` | `RecordAlertReportAndDownload_LogNoHealthDataNotesTokensOrAddresses`, `ContractProperties_NeverCarryHealthDataOrPii`, `Export_ContainsEveryKindOfDataTheUserHas`, `DeleteAccount_LeavesZeroRowsInEveryPerUserTable_AndNoFiles` |
| NFR-PRIV: explicit consent for health data (ADR 0042) | `HealthConsentService.cs`, `HealthConsentGate.cs`, `ConsentGate.tsx` | `HealthConsentTests`, `consent.test.tsx` |

## Per-user thresholds in the detectors (checked in S14)

`MeasurementHistory` reads the user's `bp.ThresholdProfile` (defaults when none) and `AnalysisService` passes it in
`DetectionContext.Thresholds`. `critical-threshold` and `elevated-streak` use it. `jump-vs-baseline`,
`mlnet-spike` and `mlnet-changepoint` are relative to the user's own series and use no absolute thresholds by design.

## Deliberate deviations

| Where | Specification | Built | Why |
|---|---|---|---|
| BR-14 | Temporal table | Trigger-kept `bp.ReadingRevision` | GDPR erasure is not possible with system versioning under schema-bound views (ADR 0017) |
| `missing-slot` detector | Listed among the detectors | A reminder e-mail from the Quartz job, no alert row | Spec 5.4.C describes the reminder; a missed slot is not an anomaly in the readings (ADR 0024, 0026). `AnomalyType.MissingSlot` stays unused |

## Mutation checks in S13e

Thirteen deliberate defects were put into a copy of the code (web: into the file, then restored) and run against the tests added in this session.

| Defect | Caught by |
|---|---|
| "Preliminary" limit `< 12` changed to `<= 12` | `Summary_ThirtyDayAverage_StopsBeingPreliminaryAtTwelveIncludedReadings` |
| Class distribution ignores the user's threshold | `Summary_ClassifiesWithTheUsersOwnThresholds` |
| Reconciliation also withdraws acknowledged alerts | `CorrectingTheReading_LeavesAnAcknowledgedAlertAlone` |
| Withdrawn alerts are never reopened | `CorrectingTheReading_WithdrawsItsOpenAlert_AndCorrectingBackReopensTheSameOne` |
| An alert that lost the race is counted as stored | `AlertStoredByAConcurrentAnalysis_IsSkipped_AndOnlyTheStoredOnesArePublished` |
| Refresh token used twice at once is accepted twice | `TheSameRefreshTokenUsedByTwoRequestsAtOnce_IsHonouredOnce` (the first version of this test missed it and was rewritten) |
| A locked account can still refresh | `FiveWrongPasswords_LockTheAccount_IncludingItsOpenSession` |
| A report id of another user counts as a repeat | `ReportIdInsertedByAConcurrentRequest_IsARepeatForItsOwner_AndAConflictForAnyoneElse` |
| File size limit off by one | `Save_OverTheSizeLimit_ThrowsAndWritesNothing` |
| Exception text returned to the caller | `UnexpectedException_Is500_WithoutAnythingFromTheException` |
| Account deletion without a password; no sign-out afterwards | `web/src/features/settings/dataSection.test.tsx` |
| Edit form starts from the wrong value | `web/src/features/today/slotCard.test.tsx` |
