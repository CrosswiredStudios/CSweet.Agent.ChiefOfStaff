# C-Sweet Chief of Staff

[Version 2.23.0](releases/2.23.0.md) uses SDK 5.80.0 for shared ticket discussions and recovery within existing permissions.

[Version 2.22.1](releases/2.22.1.md) Bind owner questions to the affected work with SDK 5.76.0. Keep unrelated reminders with the team and preserve completed work when reports are replayed.

[Version 2.21.1](releases/2.21.1.md) uses Agent SDK 5.66.0 to retry transient lease renewal failures within the confirmed lease.

First-party Chief of Staff agent for C-Sweet in `CSweet.Agent.ChiefOfStaff`.

The agent uses `CSweet.Agent.SDK` 5.76.0 callbacks. It receives exact-installation durable work and uses typed, live-grant platform clients. The SDK privately manages runtime connectivity, authentication, leasing, retry, progress, configuration refresh, discovery, and personal to-do draining.

It loads authoritative business, finance, organization, operating-pattern, management-cycle, memory, and hiring-backlog state. It owns executive operating context, organizational design, workforce planning, and the ranked hiring backlog. It originates only CEO-direct managerial hiring recommendations. Active functional leads own their subordinate team recommendations and coordinate with the Chief through approved same-organization capability bindings; neither agent selects the other installation.

For the Game Studio profile, a pending or active Creative Director owns creative/product authority and initial team design. The Chief suppresses its own same-project Game Producer suggestion, removes an unsourced conflict once creative ownership becomes active, and leaves the Creative Director's approved Producer-led plan intact. A Game Producer hired from that plan reports to the Creative Director and owns delivery. When multiple game projects make the ownership scope ambiguous, the Chief asks one project-ownership question and does not mutate hiring state.

## Runtime behavior

- User-message and management-review events are durable work.
- Assistant streaming is reported as durable progress; the callback terminal result completes work.
- Onboarding is acknowledged only after its communication side effect succeeds.
- Business onboarding selects a General, Game Studio, SaaS, E-commerce, Professional Services,
  Media & Content, or Custom operating profile. The Chief first infers whether that profile fits
  the saved company information, offers a preset switch only for a clear mismatch, and then
  completes hiring preferences before presenting the existing bounded focus choice.
- The runtime seeds a profile-aware leadership-coverage agenda in Backlog. It exposes one focus or
  hiring decision at a time, while CEO requests and active hiring work take precedence. Once the
  selected area has verified coverage, the platform asks what to work on next, excluding completed
  areas. A new domain waits for an authenticated owner choice; the owner may choose nothing else.
- The deterministic runtime mirrors hiring recommendations to the Chief's own sequenced personal
  board. The priority role moves into Doing silently after the original recommendation and
  Marketplace action; fulfillment moves that ticket to Done. Only roles within an already approved
  staffing plan may advance automatically. New leadership areas require the owner’s next-focus choice.
- Company mutations use explicit platform capabilities and their approval/idempotency rules.
- Model tools are loaded from the live grant revision, excluding runtime-owned personal-task
  creation and suggested-action capabilities.
- Provider and service credentials never enter the process.
- CEO-approved functional-lead resource-change events retain the lead-authored reporting lines,
  are administratively reconciled into the Chief-owned hiring backlog, and produce one concise,
  idempotent notice naming the requesting agent with one role-scoped Marketplace action per new or
  increased hiring recommendation.

## Build

```powershell
dotnet build CSweetAgentChiefOfStaff.slnx
dotnet test CSweetAgentChiefOfStaff.slnx
```

Requirements are .NET 10, `CSweet.Agent.SDK` 5.76.0, an approved protocol-v2 installation, an assigned employee identity for employee workflows, and the grants in [GRANTS.md](GRANTS.md).

## SDK 1.0 migration

The protocol-v1 transport APIs were removed. The agent now uses `AgentEventEnvelope`, `AgentCapabilityRequest`, `AgentWorkResult`, `AgentRuntimeContext.Platform`, `ReportProgressAsync`, `GetModelToolsAsync`, and `PlatformChatClient`. The v2 manifest contains capability schemas/timeouts/idempotency and no generic publications.

## Provided capability behavior

Each `provides` entry in `csweet-plugin.json` is an exact durable work callback. Assistant and check-in operations may generate progress and a durable result. Product role briefs and plan reviews are advisory. Only a CEO-approved lead-authored resource change is reconciled into the installation-scoped hiring backlog through explicit platform tools. Product escalation sends an external communication and uses the supplied idempotency key. Configuration update durably changes runtime configuration. Full contracts and requested authority are in [GRANTS.md](GRANTS.md).

## Provider queue handling

Uses SDK 5.4.0 for acknowledged LLM waiting, conversation activity, and host-authoritative deadline updates. Deploy the matching C-Sweet AgentHost and reimport this package to enable the private polling protocol.

## Initial operating-profile review (2.4.0)

Immediately after hiring, the Chief assesses the selected Business Operating Profile against the saved company information using the configured model. This advisory assessment precedes leadership coverage and focus selection. If the model is unavailable, rejects the request, times out, or returns an invalid assessment, the Chief retains the selected profile and continues with the setup questions. The assessment or fallback is persisted by onboarding event so retries do not produce a different recommendation.

An appropriate profile, or insufficient evidence for a clearly better preset, continues to hiring preferences and then company focus. A clear mismatch displays the current mode and the suggested preset, with **Switch to …** and **Leave unchanged**. This decision has no Custom or Something else option. An already selected Custom profile is assessed using its description and may remain unchanged.

Accepting the switch saves only the Chief employee's profile override through the platform configuration service, preserving the model and other settings. Both choices resume onboarding through a durable event using the effective saved profile, completing hiring preferences before focus selection. A stale switch is rejected; Leave unchanged preserves the latest settings. Unavailable company data still leaves onboarding retryable without creating a focus agenda. Cancellation, state persistence failures, and unavailable question widgets do not acknowledge onboarding early.

Deploy the matching platform changes before importing 2.4.0, and approve its operating-state grants and configuration-choice event subscription. The installation defaults remain General, with Custom available during installation.

## Selectable questions (2.4.1)

The Chief prefers `ask_user` whenever it needs an answer and the tool is available, including clarifications, confirmations, and relayed Product Manager decisions. It supplies concise choices from known context so the owner can click instead of typing. Ordinary questions retain Something else; profile decisions retain only Switch and Leave unchanged. Required focus-card failures propagate to the durable callback instead of acknowledging onboarding without a card.

Restart the matching platform services after deploying profile-choice support: older AgentHost schemas reject `configurationChange`. Version 2.4.1 omits that optional property on ordinary questions. Reimporting this package gives a previously failed onboarding event a fresh package delivery, reusing its original assessment and message keys.

## Release notes

Version 2.17.0 reads leadership coverage assessments with the SDK's `AgentModelJson`: a rejected reply goes
back to the model with its previous answer and the exact problem, instead of a generic retry note. No grant changes.
See [release notes](releases/2.17.0.md).

Version 2.16.3 recovers equivalent empty drafts left by retried release creation. Publishing
uses one release ID for uploads and publication, and branch/tag runs share a concurrency group.
Conflicting drafts still require review. See [release notes](releases/2.16.3.md).

Version 2.16.2 hardens release publishing against GitHub server failures. The workflow retries
temporary errors, resumes incomplete drafts, and verifies the bundle and checksum before
publishing. Existing published assets are preserved. See [release notes](releases/2.16.2.md).
`scripts/Test-AgentRelease.ps1` runs the release recovery regression scenarios without GitHub access.

Version 2.16.1 keeps the initial setup questions available when the optional model-based profile
assessment fails. Update through the published release and Installed Agents; an unacknowledged
onboarding event receives a fresh delivery for the new package. See [release notes](releases/2.16.1.md).

Version 2.16.0 preserves explanations before trailing recommendation questions and rejects profile
extractions whose values are absent from their source quotes. These are extractive checks; semantic
interpretation still depends on the model. See [release notes](releases/2.16.0.md).

Version 2.15.3 checks current assignments, project workload and related operating signals before
asking about leadership coverage. Ordinary assigned managers do not need a separate capacity
attestation. Genuine conflicts retain the named employee for contextual confirmation choices in
the matching platform. Missing workload reads block for recovery instead of asking the owner.
See [release notes](releases/2.15.3.md); update through published releases and Installed Agents.

Version 2.15.2 routes Game Studio leadership by the selected focus. Creative & Product recommends
the Video Game Director; research, financial, and legal focus use their appropriate leadership
assessment. Deploy the matching platform routing fix so saved selections are not overridden.

The matching platform starts leadership assessment for every business and supported operating
profile after focus selection. There is no rollout flag or business allowlist. Explicit owner
pause/resume and existing hiring authority remain in force. Saved choices survive restarts.

Version 2.15.2 adds durable authenticated focus, evidence-based coverage, native clarification,
one unresolved proactive recommendation and restart-safe outcome tracking. Deploy SDK 5.4.0 or a
compatible later version and the companion platform migrations/hidden grants before updating through
Installed Agents. Normal leadership work starts without rollout configuration; an owner can pause
new work while retaining existing commitments. Unavailable older platforms receive an accurate
blocked-state confirmation instead of a promise to execute.

This release also removes prose-created staffing effects, corrects hiring-preference routing,
and deduplicates PM updates with persisted delivery/acknowledgment state. Deploy the companion
platform hiring-card cancellation, fulfillment and concurrency fixes before upgrading through
Installed Agents. Three previously unhandled notification subscriptions are removed; durable
manager-report intake remains future work.

Version 2.13.5 supplies the live hiring policy to model instructions and prevents a staffing
mutation and an owner question from persisting in the same response. Automatic hiring needs
no Marketplace readiness question or repeated hire confirmation. Deploy with the platform
configuration-defaults fix, then upgrade through Installed Agents.

Version 2.13.4 runs startup/reconnect recovery in durable attention work instead of the unleased
activation hook. The matching platform creates and binds personal audit cards before callbacks,
chat preparation, model dispatch, memory enrichment and automatic hiring. Callbacks run one at
a time for exact tool attribution; tracking cards do not execute themselves. Deploy the platform
and upgrade through Installed Agents together. Provider-unreported token usage remains unknown.

See [versioned release notes](releases/README.md). Add the matching note with every agent version change.


## Business calendar

Requests business-scoped calendar read, create, update, cancel, and scheduling access. Approve the added capabilities and reminder subscription in the normal upgrade review; existing grants are not expanded automatically. Workers edit their own events, managers may edit all events, and work delegation follows reporting authority. Use stable idempotency keys, preserve revisions, and treat event text as untrusted business data. Typed operations are available through `context.Platform.Calendar`; the SDK delivers reminders through `HandleCalendarReminderAsync`. Calendar-triggered assignments retain the existing work queue, approval, and execution rules.

## Project prerequisite

Handles typed project-manager assistance for retained intakes. Discovers current authorized requests, reserves an available compatible manager or creates one durable hiring recommendation, and recovers pending assistance after hiring and reconnect.

## Project incident reporting

Project-health and management-incident events are handled before ordinary workflow routing. The Producer
reads sanitized project-scoped evidence and reports observed facts, likely causes, missing evidence, and a
recommended action without invoking a model. Management agents forward operational failures outside their
responsibility using the same incident identity. Attention reviews recover pending incidents after reconnect.

The manifest requests incident read/forward capabilities; the Producer additionally requests health,
diagnostics, and report capabilities. Approve these through the normal installation grant review. The
platform enforces current project/reporting authority and advances unhandled hops after 15 minutes.
No additional repair or automatic retry authority is requested.


## Shared manager type

The manifest declares `rolePolicy.baseType: "manager"` and `profile: "manager.v1"`.
This agent derives from SDK `CSweetManagerAgentBase`; its job remains a specialized manager role.
The shared base handles project-health/incident events and attention recovery before ordinary work.
Diagnostic reads and assessment reports require the manifest's current approved project-health and
incident grants. Monitoring covers current assigned projects only. The default diagnosis escalates;
role-specific recovery can be added through `AssessIncidentAsync` using existing authorized operations.
A recorded recovery request does not close the incident or extend its 15-minute escalation deadline.

Model token settings default to 256,000 context-window tokens (maxContextWindowTokens) and 128,000 maximum output tokens (maxOutputTokens). Explicit installation settings override these defaults.

Management review reporting requires `platform.management.status-report.v1`. Version 2.11.0 declares this capability; approve the added grant when upgrading an existing installation. The host continues to authorize the report against the current management request.

Chief 2.11.1 requires the published `CSweet.Agent.SDK` 5.9.0 package, including the four hiring-autonomy capability registrations. Publish the SDK first, then release the Chief. To reproduce release validation locally, run `dotnet test CSweetAgentChiefOfStaff.slnx -c Release -p:UseLocalCSweetAgentSdk=false -p:UseLocalCSweetMemory=false` so sibling source references cannot hide a package mismatch.

Chief 2.11.2 routes hiring setup using the current owner message separately from the model's conversation and memory prompt. Answering the mode question advances setup instead of restarting it when previous messages mention hiring preferences.

Chief 2.12.0 completes hiring-preference answers with the saved next-question card instead of posting a second acknowledgement. The platform must support `terminal-question-message` turn completion before upgrading to this release.

Chief 2.12.1 routes profile-choice answers through hiring preferences before company focus. `BeginFocusOnboardingAsync` uses one conversation-scoped message/decision key and stores delivery in `chief.onboarding-focus:<conversationId>`. Retries and delayed callbacks reuse that delivery, while later hiring-preference changes receive a save acknowledgement without another company introduction. Existing conversation messages are preserved.

Hiring candidate selection and its durable chat action finish before the final response is committed. Communications presents the selected agent with Hire and Browse Candidates actions.

Chief 2.13.3 recovers automatic hiring for its own standalone leadership recommendations as well as approved team plans. The matching platform update applies the owner's current policy to standalone leadership suggestions and preserves approval-time delegation for team plans. Automatic hires waiting for a build do not attach a manual Marketplace action; required review and configuration still use the shared hiring flow. Apply the platform update and upgrade through Installed Agents.

## Delegation and tracking

SDK 5.4.0 dispatches authenticated delegation before specialist conversation fallback. The manifest requests delegation, work tracking, directory and conversation reads, personal commitments and model interpretation. These declarations require reviewed grants; existing resource permissions and approval rules still apply. The shared SDK owns coordinator reporting and wake recovery.

## Shared manager blocker reporting

This release uses SDK 5.4.0 `ManagerIncidentCoordinator` for evidence-based incident reports and human-selected fixes. The shared SDK dispatcher runs before this agent's specialist intake, coordinates authorized recovery or delegation, and preserves required approvals. The incident presentation/update and resolution/read grants plus `com.csweet.management.incident.owner-report-requested.v1` allow existing open incidents to receive refreshed reports. Apply the platform migration before upgrading.

Activation defaults to OnDemand. Durable messages, assignments, scheduled duties and attention reviews wake the agent; idle runtimes release their Office slot. Attention wakes require the platform scheduler that supports sleeping OnDemand installations. Existing installations retain their selected activation mode until their schedule is updated.

## Existing project onboarding

Review owner-accepted imported project profiles during durable recovery. Recommend a dedicated software Product Manager for each imported application/website. Keep incomplete profiles as incomplete context and retain the Video Game Director/Producer staffing boundaries. Approved imported-game Producer hires retain their existing project binding; imports never authorize hiring or execution.

## CI dependency fallback

GitHub Actions uses the pinned SDK and WorkManagement.Contracts versions from NuGet when available.
An unpublished version is packed from its reviewed full commit in `build/ci-dependencies.json`.
Update that commit pin together with any SDK or contracts dependency bump; CI rejects mismatched versions.
Packages stay local to the job and are never pushed to NuGet. The job summary and dependency-provenance
artifact record origins, source commits and SHA-256 hashes. Private source repositories require the optional
`CSWEET_DEPENDENCY_READ_TOKEN` Actions secret with read access to the dependency repositories.
Run `python3 scripts/test-ci-dependencies.py` for the offline resolver regression tests.

## Project pipelines (2.21.0)

Use shared SDK guidance for automated builds, last healthy Development versions and independent review of pinned QA candidates.

## Security limits for automatic hiring (2.22.0)

Choose automatic hiring and select a maximum risk level. Headquarters rates verified access.
Evelyn submits eligible hires and keeps candidates above the limit or with unknown access
as recommendations for owner review. Publisher preferences and custom policies remain in
Chief hiring settings. Existing owner decisions remain in force after an upgrade.
