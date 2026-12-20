using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.Agent.Testing;
using CSweet.Agents.ChiefOfStaff.Agent;
using CSweet.Agents.ChiefOfStaff.Contracts;
using CSweet.Agents.ChiefOfStaff.Orchestration;
using CSweet.Agents.ChiefOfStaff.Profiles;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

namespace CSweet.Agents.ChiefOfStaff.Tests.Profiles;

public sealed class OperatingProfileOnboardingTests
{
    // The local model returned this acknowledgment when the direct message missed the policy handler.
    private const string IncidentReply = """
        Noted as your standing preference, Matt — I'll let the runtime act on my recommendations rather than asking you to vet each candidate in chat.

        Two facts about the current state:

        - The live hiring setting on my installation is still **owner review required**. That switch is yours in Chief hiring settings; I can't and won't widen my own authority.

        - One role is open: **Video Game Director** (priority 1, unfilled) — the CEO-direct owner of your game portfolio, approved pitches, and game-team staffing. While the setting stands, it stops at candidate review for your approval.

        Nobody has been hired yet. Once that setting is on automatic, the runtime selects and hires the Director under the platform's own authorization checks.
        """;

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("You can just automatically hire your recommended candidates moving forward", HiringSelectionMode.Automatic)]
    [InlineData("Please recommend candidates for my approval", HiringSelectionMode.RecommendCandidates)]
    [InlineData("Let me choose candidates from now on", HiringSelectionMode.ChooseCandidates)]
    [InlineData("Hire automatically", HiringSelectionMode.Automatic, true)]
    public async Task OwnerHiringInstructionControlsNextHiringWake(string instruction, HiringSelectionMode mode, bool highRisk = false)
    {
        var initialMode = mode == HiringSelectionMode.Automatic ? HiringSelectionMode.ChooseCandidates : HiringSelectionMode.Automatic;
        var policy = new HiringPolicyResponse(Guid.NewGuid(), 1, new(initialMode), true, SetupStage: "complete");
        var h = new Harness(IncidentReply, hiringPolicy: policy);
        foreach (var capability in new[] { PlatformCapabilities.FinanceProfileRead, PlatformCapabilities.OrganizationSnapshotRead,
            PlatformCapabilities.ManagementCycleRead, PlatformCapabilities.HiringRecommendationList, PlatformCapabilities.BusinessPatternSearch })
            h.Runtime.RegisterCapability<JsonElement, JsonElement>(capability, (_, _) =>
                throw new PlatformCapabilityException(capability, PlatformCapabilityErrorCode.Denied, "Optional operating context unavailable"));
        var turn = Guid.NewGuid();
        var authorityTurn = Guid.NewGuid();
        var recommendation = Guid.NewGuid();
        var selections = new List<Guid>();
        var submissions = new List<Guid>();
        var candidate = new AvailableAgent("candidate", "director", AgentCatalogSource.Installed, [], AgentAvailabilityState.AvailableToInstall,
            null, "Director", "Direct the studio", "C-Sweet", "Leadership", [], [], [], 0, "USD", null, 0, null, null, 1, "First party");
        h.Runtime.RegisterCapability<JsonElement, HiringPolicyResponse>(HiringAutonomyCapabilities.Read, (_, _) => Task.FromResult(policy))
            .RegisterCapability<CaptureHiringPolicyDecisionRequest, HiringPolicyResponse>(HiringAutonomyCapabilities.CaptureDecision, (request, _) =>
            {
                Assert.Equal(policy.Revision, request.ExpectedRevision);
                Assert.Equal(policy.Revision == 1 ? turn : authorityTurn, request.AnswerTurnId);
                var complete = mode != HiringSelectionMode.Automatic || request.AnswerTurnId == authorityTurn;
                policy = policy with { Revision = policy.Revision + 1, Settings = new(mode, AutomaticHiringLevel.MediumRisk),
                    SetupComplete = complete, SetupStage = complete ? "complete" : "level" };
                return Task.FromResult(policy);
            })
            .RegisterCapability<SelectHiringCandidateRequest, HiringCandidateSelectionResponse>(HiringAutonomyCapabilities.SelectCandidate, (request, _) =>
            {
                selections.Add(request.RecommendationId);
                var effective = policy.SetupComplete && !highRisk ? policy.Settings.Mode : HiringSelectionMode.RecommendCandidates;
                return Task.FromResult(new HiringCandidateSelectionResponse(request.RecommendationId, effective,
                    effective == HiringSelectionMode.ChooseCandidates ? null : candidate with
                    { AccessAssessment = highRisk ? new(AgentAccessRisk.High, "Bank activity") : new(AgentAccessRisk.Medium, "Project access") },
                    highRisk ? "Owner review required for bank activity" : "Eligible candidate"));
            })
            .RegisterCapability<SubmitDelegatedHireRequest, DelegatedHireResponse>(HiringAutonomyCapabilities.Submit, (request, _) =>
            {
                submissions.Add(request.RecommendationId);
                return Task.FromResult(new DelegatedHireResponse(request.RecommendationId, Guid.NewGuid(), "Queued", null));
            });
        AgentTestHost Restart() => new(h.NewAgent(), h.Runtime, businessId: h.OrganizationId.ToString(), installationId: policy.InstallationId.ToString());
        UserMessageReceived Message(string content, Guid id) => new(Guid.NewGuid(), h.ConversationId.ToString(), Guid.NewGuid().ToString(), content, null, id);
        var host = Restart();
        var received = await host.DeliverEventAsync(ChiefOfStaffProfile.UserMessageReceivedEvent, Message(instruction, turn));
        Assert.True(received.Succeeded, received.Error);
        if (mode == HiringSelectionMode.Automatic)
        {
            var card = Assert.Single(h.Decisions.Values);
            Assert.Equal(HiringRiskChoice.Prompt, card.Prompt);
            var pending = await host.DeliverEventAsync(HiringCandidateReviewWake.EventType, new HiringCandidateReviewWake(recommendation));
            Assert.True(pending.Succeeded, pending.Error);
            Assert.Empty(submissions);
            var medium = Assert.Single(card.Options, x => x.Id == "medium");
            var answered = await Restart().DeliverEventAsync(ChiefOfStaffProfile.UserMessageReceivedEvent,
                Message($"Decision: {card.Prompt}\nAnswer: {medium.Label}", authorityTurn));
            Assert.True(answered.Succeeded, answered.Error);
        }
        Assert.True(policy.SetupComplete);
        Assert.Equal(mode, policy.Settings.Mode);
        var wake = await Restart().DeliverEventAsync(HiringCandidateReviewWake.EventType, new HiringCandidateReviewWake(recommendation));
        Assert.True(wake.Succeeded, wake.Error);
        Assert.Equal(recommendation, selections.Last());
        if (highRisk)
        {
            var replay = await Restart().DeliverEventAsync(HiringCandidateReviewWake.EventType, new HiringCandidateReviewWake(recommendation));
            Assert.True(replay.Succeeded, replay.Error);
            Assert.All(selections, id => Assert.Equal(recommendation, id));
        }
        Assert.Equal(mode == HiringSelectionMode.Automatic && !highRisk ? new[] { recommendation } : Array.Empty<Guid>(), submissions);
        Assert.Equal(0, h.Model.Calls);
    }
    [Fact]
    public async Task StaleHiringAnswerDoesNotReopenWizardOrClaimASave()
    {
        var policy = new HiringPolicyResponse(Guid.NewGuid(), 1, new(), true, SetupStage: "complete");
        var harness = new Harness(Assessment(true, "general", 0.95), hiringPolicy: policy);
        harness.Runtime.RegisterCapability<CaptureHiringPolicyDecisionRequest, HiringPolicyResponse>(HiringAutonomyCapabilities.CaptureDecision,
            (_, _) => throw new PlatformCapabilityException(HiringAutonomyCapabilities.CaptureDecision,
                PlatformCapabilityErrorCode.ValidationFailed, "Stale decision"));
        await harness.AnswerHiringAsync("Decision: How should I help with hiring?\nAnswer: Automatic hiring");
        Assert.Empty(harness.Decisions);
        Assert.Empty(harness.Messages);
        Assert.Empty(harness.States);
        Assert.Equal(0, harness.Model.Calls);
        Assert.Contains(harness.Runtime.Progress, x => x.TryGetProperty("delta", out var delta) &&
            delta.GetString() == "That hiring choice is no longer current. Your preferences were not changed.");
    }

    [Fact]
    public async Task Hiring_AnsweredModeInsidePlatformPromptAdvancesToPublishers()
    {
        var policy = new HiringPolicyResponse(Guid.NewGuid(), 0, new(), false);
        var harness = new Harness(Assessment(true, "general", 0.95), hiringPolicy: policy);
        await harness.HireAsync();
        var text = "<platform_interaction_context>Use hiring preferences.</platform_interaction_context>\n" +
            "<memory_context>Let's change hiring preferences.</memory_context>\n" +
            "<current_user_message>\nDecision: How should I help with hiring?\nAnswer: Recommend candidates\n</current_user_message>";
        await harness.Agent.HandleEventAsync(Event(ChiefOfStaffProfile.UserMessageReceivedEvent, Guid.NewGuid(),
            new UserMessageReceived(Guid.NewGuid(), harness.ConversationId.ToString(), Guid.NewGuid().ToString(), text, null, Guid.NewGuid())),
            harness.Context, CancellationToken.None);
        Assert.Equal(1, harness.CapturedHiringAnswers);
        Assert.Single(harness.Decisions.Values, x => x.Prompt == "How should I help with hiring?");
        Assert.Single(harness.Decisions.Values, x => x.Prompt == "Which publishers should I consider for hiring?");
        var terminal = Assert.Single(harness.Runtime.Progress);
        Assert.Equal("terminal-question-message", terminal.GetProperty("kind").GetString());
        Assert.Equal(string.Empty, terminal.GetProperty("delta").GetString());
        Assert.True(terminal.GetProperty("isFinal").GetBoolean());
    }

    [Fact]
    public void Hiring_CurrentStructuredMessageTakesPriorityOverHistoryAndMemory()
    {
        var incoming = new UserMessageReceived(Guid.NewGuid(), "chat", "owner", "Change hiring preferences", null)
            { CurrentMessageContent = "What are we working on?" };
        Assert.Equal("What are we working on?", ChiefOfStaffAgent.ReadCurrentUserMessage(incoming));
    }

    [Theory]
    [InlineData(true, "general", 0.95, false)]
    [InlineData(false, "game-studio", 0.95, true)]
    [InlineData(false, "game-studio", 0.50, false)]
    [InlineData(false, "general", 0.95, false)]
    public async Task Hiring_AssessesProfileBeforeCreatingTheFirstPhase(bool appropriate, string suggested, double confidence, bool mismatch)
    {
        var harness = new Harness(Assessment(appropriate, suggested, confidence));
        await harness.HireAsync();
        Assert.Equal(1, harness.Model.Calls);
        Assert.Equal(1, harness.Completions);
        var decision = Assert.Single(harness.Decisions.Values);
        if (mismatch)
        {
            Assert.Equal("game-studio", decision.ConfigurationChange!.ProposedValue);
            Assert.Equal("general", decision.ConfigurationChange.CurrentValue);
            Assert.Equal(["apply", "leave-unchanged"], decision.Options.Select(x => x.Id));
            Assert.Empty(harness.Todos);
            Assert.Contains("current operating mode is General", Assert.Single(harness.Messages.Values));
            Assert.Contains("Game Studio", Assert.Single(harness.Messages.Values));
        }
        else
        {
            Assert.Null(decision.ConfigurationChange);
            Assert.Equal(["product", "research", "financial", "legal"], decision.Options.Select(x => x.Id));
            Assert.Equal(4, harness.Todos.Count);
        }
        Assert.Contains("subscription accounting", harness.Model.Prompt);
        Assert.Contains("customDescription", harness.Model.Prompt);
    }

    [Fact]
    public async Task RetryAfterRestart_ReusesSavedAssessmentAndDecision()
    {
        var harness = new Harness(Assessment(false, "game-studio", 0.95));
        await harness.HireAsync();
        harness.Agent = harness.NewAgent();
        harness.Model.Response = "invalid if inference runs again";
        await harness.HireAsync();
        Assert.Equal(1, harness.Model.Calls);
        Assert.Single(harness.States);
        Assert.Single(harness.Messages);
        Assert.Single(harness.Decisions);
        Assert.Empty(harness.Todos);
    }

    [Fact]
    public async Task OnboardingRetryAfterSettingsRefresh_DoesNotCreateAnotherFocusPhase()
    {
        var harness = new Harness(Assessment(false, "game-studio", 0.95));
        await harness.HireAsync();
        var settings = new Dictionary<string, JsonElement>
        {
            ["llmProviderId"] = JsonSerializer.SerializeToElement(Guid.NewGuid().ToString("D")),
            ["llmModel"] = JsonSerializer.SerializeToElement("test-model"),
            ["businessOperatingProfile"] = JsonSerializer.SerializeToElement("game-studio")
        };
        var updated = await new AgentTestRuntime().ExecuteCapabilityAsync(harness.Agent,
            AgentConfigurationCapabilities.Update, new UpdateAgentConfigurationRequest(settings));
        Assert.True(updated.Succeeded);
        await harness.HireAsync();
        Assert.Single(harness.Decisions);
        Assert.Single(harness.Messages);
        Assert.Empty(harness.Todos);
        Assert.Equal(1, harness.Model.Calls);
    }

    [Theory]
    [InlineData("apply", "game-studio", "creative-product")]
    [InlineData("leave-unchanged", "general", "product")]
    [InlineData("leave-unchanged", "custom", "product")]
    public async Task Answer_ResumesFocusUsingTheSavedEffectiveProfileWithoutAnotherInference(string choice, string profile, string firstFocus)
    {
        var harness = new Harness(Assessment(false, "game-studio", 0.95));
        var eventId = Guid.NewGuid();
        var answer = Event(ChiefOfStaffAgent.ConfigurationChoiceAnsweredEvent, eventId, new
        {
            decisionId = eventId, organizationId = harness.OrganizationId, conversationId = harness.ConversationId,
            key = "businessOperatingProfile", value = profile, selectedOptionId = choice
        });
        await harness.Agent.HandleEventAsync(answer, harness.Context, CancellationToken.None);
        await harness.Agent.HandleEventAsync(answer, harness.Context, CancellationToken.None);
        Assert.Equal(0, harness.Model.Calls);
        Assert.Equal(firstFocus, Assert.Single(harness.Decisions.Values).Options[0].Id);
        Assert.Single(harness.Messages);
        Assert.Equal(4, harness.Todos.Count);
        Assert.All(harness.Todos.Keys, x => Assert.Contains($"leadership-coverage:{profile}:", x));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"currentProfileAppropriate\":false,\"recommendedProfileKey\":\"custom\",\"confidence\":0.99,\"reason\":\"custom\"}")]
    [InlineData("{\"currentProfileAppropriate\":false,\"recommendedProfileKey\":\"invented\",\"confidence\":0.99,\"reason\":\"unknown\"}")]
    public async Task InvalidInference_ContinuesWithSelectedProfileAndReusesFallbackOnRetry(string response)
    {
        var harness = new Harness(response);
        await harness.HireAsync();
        harness.Agent = harness.NewAgent();
        harness.Model.Response = Assessment(false, "game-studio", 0.99);
        await harness.HireAsync();
        var decision = Assert.Single(harness.Decisions.Values);
        Assert.Null(decision.ConfigurationChange);
        Assert.Equal("product", decision.Options[0].Id);
        Assert.Single(harness.Messages);
        Assert.Equal(4, harness.Todos.Count);
        Assert.Equal(1, harness.Model.Calls);
        Assert.Equal(2, harness.Completions);
        var saved = Assert.Single(harness.States.Values, x => x.StateKey.StartsWith("chief.onboarding-profile:"));
        Assert.Contains("selected profile was retained", saved.Payload.GetRawText());
    }

    [Theory]
    [InlineData("provider", false)]
    [InlineData("provider", true)]
    [InlineData("factory", false)]
    [InlineData("http", false)]
    [InlineData("timeout", false)]
    [InlineData("deadline", false)]
    public async Task ModelFailure_StillPresentsOneSetupQuestionAndAcknowledgesOnboarding(string failure, bool setupComplete)
    {
        var policy = new HiringPolicyResponse(Guid.NewGuid(), 0, new(), setupComplete,
            SetupStage: setupComplete ? "complete" : "mode");
        var harness = new Harness("unused", hiringPolicy: policy);
        harness.Model.Failure = failure switch
        {
            "http" => new HttpRequestException("Provider unavailable"),
            "timeout" => new OperationCanceledException("Provider timeout"),
            "deadline" => new TimeoutException("Provider deadline"),
            _ => new PlatformCapabilityException(PlatformCapabilities.LlmChatStream,
                PlatformCapabilityErrorCode.Unavailable, "Provider rejected the request",
                failureCode: "llm.request_failed", retryable: false)
        };
        harness.Model.FailCreation = failure == "factory";
        await harness.HireAsync();
        harness.Agent = harness.NewAgent();
        await harness.HireAsync();
        Assert.Single(harness.Messages);
        var decision = Assert.Single(harness.Decisions.Values);
        Assert.Null(decision.ConfigurationChange);
        Assert.Equal(setupComplete ? "product" : "recommend", decision.Options[0].Id);
        Assert.Equal(2, harness.Completions);
        Assert.Equal(failure == "factory" ? 0 : 1, harness.Model.Calls);
    }

    [Theory]
    [InlineData("game-studio", "creative-product")]
    [InlineData("custom", "product")]
    public async Task AssessmentFallback_PreservesTheSelectedProfile(string profile, string firstFocus)
    {
        var harness = new Harness("invalid assessment");
        var updated = await harness.Runtime.ExecuteCapabilityAsync(harness.Agent,
            AgentConfigurationCapabilities.Update, new UpdateAgentConfigurationRequest(new Dictionary<string, JsonElement>
            {
                ["llmProviderId"] = JsonSerializer.SerializeToElement(Guid.NewGuid().ToString("D")),
                ["llmModel"] = JsonSerializer.SerializeToElement("test-model"),
                ["businessOperatingProfile"] = JsonSerializer.SerializeToElement(profile),
                ["customBusinessDescription"] = JsonSerializer.SerializeToElement("Custom business")
            }));
        Assert.True(updated.Succeeded);
        await harness.HireAsync();
        var saved = Assert.Single(harness.States.Values, x => x.StateKey.StartsWith("chief.onboarding-profile:"));
        Assert.Equal(profile, saved.Payload.GetProperty("currentProfileKey").GetString());
        Assert.Equal(firstFocus, Assert.Single(harness.Decisions.Values).Options[0].Id);
        Assert.Null(Assert.Single(harness.Decisions.Values).ConfigurationChange);
        Assert.Equal(1, harness.Completions);
    }

    [Fact]
    public async Task CancelledAssessment_DoesNotPersistFallbackOrAcknowledgeOnboarding()
    {
        var harness = new Harness("unused");
        using var cancellation = new CancellationTokenSource();
        harness.Model.BeforeResponse = cancellation.Cancel;
        harness.Model.Failure = new OperationCanceledException(cancellation.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.HireAsync(cancellation.Token));
        Assert.Empty(harness.States);
        Assert.Empty(harness.Messages);
        Assert.Empty(harness.Decisions);
        Assert.Equal(0, harness.Completions);
    }

    [Fact]
    public async Task MissingCompanyProfile_DoesNotGuessOrStartFocus()
    {
        var harness = new Harness(Assessment(false, "game-studio", 0.95), missingBusiness: true);
        var failure = await Assert.ThrowsAsync<PlatformCapabilityException>(harness.HireAsync);
        Assert.True(failure.Retryable);
        Assert.Equal(0, harness.Model.Calls);
        Assert.Empty(harness.Todos);
        Assert.Equal(0, harness.Completions);
    }

    [Theory]
    [InlineData(true, "general")]
    [InlineData(false, "game-studio")]
    public async Task RequiredAskFailure_KeepsOnboardingUnacknowledgedAndRetriesTheSameQuestion(bool appropriate, string suggested)
    {
        var harness = new Harness(Assessment(appropriate, suggested, 0.95)) { FailQuestions = true };
        await Assert.ThrowsAsync<PlatformCapabilityException>(harness.HireAsync);
        Assert.Equal(0, harness.Completions);
        Assert.Empty(harness.Decisions);
        harness.FailQuestions = false;
        await harness.HireAsync();
        Assert.Equal(1, harness.Completions);
        Assert.Equal(1, harness.Model.Calls);
        Assert.Single(harness.Messages);
        Assert.Single(harness.Decisions);
    }

    [Fact]
    public void OrdinaryQuestions_OmitConfigurationExtensionForOlderAskToolSchemas()
    {
        var request = new RequestUserInputRequest(Guid.NewGuid(), null, Guid.NewGuid(), "Choose a focus",
            [new("a", "Product"), new("b", "Research")], "a", "ordinary-question");
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var ordinary = JsonSerializer.SerializeToElement(request, options);
        Assert.False(ordinary.TryGetProperty("configurationChange", out _));
        var profileChoice = JsonSerializer.SerializeToElement(request with
            { ConfigurationChange = new("businessOperatingProfile", "general", "game-studio") }, options);
        Assert.Equal("game-studio", profileChoice.GetProperty("configurationChange").GetProperty("proposedValue").GetString());
    }

    [Fact]
    public void RelayedQuestion_UsesDistinctBoundedChoicesAndKeepsTheRecommendation()
    {
        var escalation = new ProductEscalationRequest(Guid.NewGuid(), Guid.NewGuid(), "Launch", "Which launch?", "Timing",
            ["Alpha", "Beta", " beta ", "Gamma", "Delta", "Epsilon"], "Epsilon", Guid.NewGuid(), "relay");
        var choices = ChiefOfStaffAgent.BuildEscalationOptions(escalation);
        Assert.Equal(4, choices.Count);
        Assert.Equal("Epsilon", choices[0].Label);
        Assert.Equal(4, choices.Select(x => x.Label).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var confirmation = ChiefOfStaffAgent.BuildEscalationOptions(escalation with { Options = ["Beta"] });
        Assert.Equal(["Beta", "Discuss alternatives"], confirmation.Select(x => x.Label));
    }

    [Theory]
    [InlineData("mode", "recommend")]
    [InlineData("level", "medium")]
    [InlineData("costs", "free")]
    [InlineData("permissions", "none")]
    [InlineData("publishers", "prefer")]
    public async Task Hiring_AsksOnePolicyQuestionBeforeFocusAndRetriesWithoutDuplicates(string stage, string recommended)
    {
        var policy = new HiringPolicyResponse(Guid.NewGuid(), 0, new(), false, SetupStage: stage);
        var harness = new Harness(Assessment(true, "general", 0.95), hiringPolicy: policy);
        await harness.HireAsync(); await harness.HireAsync();
        var decision = Assert.Single(harness.Decisions.Values);
        Assert.Equal(recommended, decision.RecommendedOptionId);
        Assert.StartsWith($"hiring-policy:{policy.InstallationId:N}:{stage}:", decision.IdempotencyKey);
        Assert.Single(harness.Messages);
        Assert.Empty(harness.Todos);
        Assert.DoesNotContain("focus", decision.Prompt, StringComparison.OrdinalIgnoreCase);
        Assert.All(decision.Options, option =>
        {
            Assert.StartsWith("I", option.Description);
            Assert.False(string.IsNullOrWhiteSpace(option.Impact));
            Assert.Contains("you", option.Description + " " + option.Impact, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact, Trait("Category", "AgentHarness")]
    public async Task AutomaticHiringAnswerPresentsEvelynsAuthorityAndTheOwnersTradeoff()
    {
        var policy = new HiringPolicyResponse(Guid.NewGuid(), 0, new(), false, SetupStage: "mode");
        var harness = new Harness("unused", hiringPolicy: policy);
        var turn = Guid.NewGuid();
        harness.Runtime.RegisterCapability<CaptureHiringPolicyDecisionRequest, HiringPolicyResponse>(HiringAutonomyCapabilities.CaptureDecision,
            (request, _) =>
            {
                Assert.Equal(turn, request.AnswerTurnId);
                return Task.FromResult(policy with { SetupStage = "level", Revision = 1 });
            });
        var host = new AgentTestHost(harness.Agent, harness.Runtime, businessId: harness.OrganizationId.ToString(), installationId: policy.InstallationId.ToString());
        var answer = new UserMessageReceived(Guid.NewGuid(), harness.ConversationId.ToString(), Guid.NewGuid().ToString(),
            "Decision: How should I help with hiring?\nAnswer: Automatic hiring", null, turn);
        var result = await host.DeliverEventAsync(ChiefOfStaffProfile.UserMessageReceivedEvent, answer);
        Assert.True(result.Succeeded, result.Error);
        var decision = Assert.Single(harness.Decisions.Values);
        Assert.Equal(HiringRiskChoice.Prompt, decision.Prompt);
        Assert.Equal("medium", decision.RecommendedOptionId);
        var retryHost = new AgentTestHost(harness.NewAgent(), harness.Runtime, businessId: harness.OrganizationId.ToString(), installationId: policy.InstallationId.ToString());
        var replay = await retryHost.DeliverEventAsync(ChiefOfStaffProfile.UserMessageReceivedEvent, answer);
        Assert.True(replay.Succeeded, replay.Error);
        var retained = Assert.Single(harness.Decisions.Values);
        Assert.Equal(decision.IdempotencyKey, retained.IdempotencyKey);
        Assert.Equal(decision.ConversationMessageId, retained.ConversationMessageId);
        Assert.Equal(HiringRiskChoice.Options.Select(x => (x.Id, x.Label, x.Description)),
            retained.Options.Select(x => (x.Id, x.Label, x.Description)));
        Assert.All(retained.Options, x => Assert.Contains("unclassified", x.Impact));
    }

    [Fact]
    public async Task Hiring_WithSavedPreferencesContinuesToCompanyFocus()
    {
        var policy = new HiringPolicyResponse(Guid.NewGuid(), 1, new(), true, SetupStage: "complete");
        var harness = new Harness(Assessment(true, "general", 0.95), hiringPolicy: policy);
        await harness.HireAsync();
        Assert.Contains("focus", Assert.Single(harness.Decisions.Values).Prompt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ProfileChoice_CompletesHiringBeforeFocus_AndDelayedCallbacksDoNotRepeatIntroduction()
    {
        var policy = new HiringPolicyResponse(Guid.NewGuid(), 0, new(), false);
        var harness = new Harness(Assessment(false, "game-studio", 0.95), hiringPolicy: policy);
        await harness.HireAsync();
        var answer = Event(ChiefOfStaffAgent.ConfigurationChoiceAnsweredEvent, Guid.NewGuid(), new
        {
            decisionId = Guid.NewGuid(), organizationId = harness.OrganizationId, conversationId = harness.ConversationId,
            key = "businessOperatingProfile", value = "game-studio", selectedOptionId = "apply"
        });
        await harness.Agent.HandleEventAsync(answer, harness.Context, CancellationToken.None);
        Assert.DoesNotContain(harness.Messages.Values, x => x.Contains("leadership coverage"));
        Assert.Contains(harness.Decisions.Values, x => x.Prompt == "How should I help with hiring?");
        Assert.Empty(harness.Todos);

        var configured = await harness.Runtime.ExecuteCapabilityAsync(harness.Agent, AgentConfigurationCapabilities.Update,
            new UpdateAgentConfigurationRequest(new Dictionary<string, JsonElement>
            {
                ["llmProviderId"] = JsonSerializer.SerializeToElement(Guid.NewGuid().ToString("D")),
                ["llmModel"] = JsonSerializer.SerializeToElement("test-model"),
                ["businessOperatingProfile"] = JsonSerializer.SerializeToElement("game-studio")
            }));
        Assert.True(configured.Succeeded);

        await harness.AnswerHiringAsync("Decision: How should I help with hiring?\nAnswer: Recommend candidates");
        Assert.DoesNotContain(harness.Messages.Values, x => x.Contains("leadership coverage"));
        var turnId = Guid.NewGuid();
        await harness.AnswerHiringAsync("Decision: Which publishers should I consider for hiring?\nAnswer: Prefer first-party", turnId);
        var focus = Assert.Single(harness.Decisions.Values, x => x.Prompt.Contains("focus first"));
        Assert.Equal("creative-product", focus.Options[0].Id);
        var focusMessageId = focus.ConversationMessageId;
        harness.Agent = harness.NewAgent();
        await harness.Agent.HandleEventAsync(answer, harness.Context, CancellationToken.None);
        await harness.HireAsync();
        await harness.AnswerHiringAsync("Decision: Which publishers should I consider for hiring?\nAnswer: Prefer first-party", turnId);
        Assert.Single(harness.Messages.Values, x => x.Contains("leadership coverage"));
        Assert.Single(harness.Decisions.Values, x => x.Prompt.Contains("focus first"));
        Assert.Equal(focusMessageId!.Value.ToString("D"), harness.Runtime.Progress.Last().GetProperty("metadata").GetProperty("messageId").GetString());
    }

    [Fact]
    public async Task LaterHiringPreferenceChange_AcknowledgesSaveWithoutRepeatingFocus()
    {
        var policy = new HiringPolicyResponse(Guid.NewGuid(), 1, new(), true, SetupStage: "complete");
        var harness = new Harness(Assessment(true, "general", 0.95), hiringPolicy: policy);
        await harness.HireAsync();
        await harness.AnswerHiringAsync("Decision: How should I help with hiring?\nAnswer: Recommend candidates");
        await harness.AnswerHiringAsync("Decision: Which publishers should I consider for hiring?\nAnswer: Prefer first-party");
        Assert.Single(harness.Messages.Values, x => x.Contains("leadership coverage"));
        Assert.Single(harness.Decisions.Values, x => x.Prompt.Contains("focus first"));
        Assert.Contains(harness.Runtime.Progress, x => x.TryGetProperty("delta", out var delta) &&
            delta.GetString() == "Your hiring preferences are saved.");
    }

    [Fact]
    public async Task FocusStateWriteFailure_RetriesAfterRestartWithoutRepeatingMessageOrDecision()
    {
        var policy = new HiringPolicyResponse(Guid.NewGuid(), 1, new(), true, SetupStage: "complete");
        var harness = new Harness(Assessment(true, "general", 0.95), hiringPolicy: policy) { FailFocusStateWrites = true };
        await Assert.ThrowsAsync<PlatformCapabilityException>(harness.HireAsync);
        Assert.Equal(0, harness.Completions);
        Assert.Single(harness.Messages);
        Assert.Single(harness.Decisions);
        Assert.DoesNotContain(harness.States.Keys, x => x.StartsWith("chief.onboarding-focus:"));
        harness.Agent = harness.NewAgent();
        harness.FailFocusStateWrites = false;
        await harness.HireAsync();
        Assert.Single(harness.Messages);
        Assert.Single(harness.Decisions);
        Assert.Contains(harness.States.Keys, x => x.StartsWith("chief.onboarding-focus:"));
        Assert.Equal(1, harness.Completions);
    }

    private static string Assessment(bool appropriate, string key, double confidence) => JsonSerializer.Serialize(new
        { currentProfileAppropriate = appropriate, recommendedProfileKey = key, confidence, reason = "The company develops its own games." });
    private static AgentEventEnvelope Event(string name, Guid id, object payload) => new(Guid.NewGuid(), id, name,
        JsonSerializer.SerializeToElement(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)), DateTimeOffset.UtcNow, "profile-test");

    private sealed class Harness
    {
        public Guid OrganizationId { get; } = Guid.NewGuid();
        public Guid ConversationId { get; } = Guid.NewGuid();
        private Guid EmployeeId { get; } = Guid.NewGuid();
        private Guid EventId { get; } = Guid.NewGuid();
        public AgentRuntimeContext Context { get; }
        public AgentTestRuntime Runtime { get; }
        public ChiefOfStaffAgent Agent { get; set; }
        public FakeModel Model { get; }
        public int Completions { get; private set; }
        public int CapturedHiringAnswers { get; private set; }
        public bool FailQuestions { get; set; }
        public bool FailFocusStateWrites { get; set; }
        public Dictionary<string, AgentOperatingStateResponse> States { get; } = [];
        public Dictionary<string, string> Messages { get; } = [];
        public Dictionary<string, RequestUserInputRequest> Decisions { get; } = [];
        public Dictionary<string, JsonElement> Todos { get; } = [];
        private Dictionary<string, Guid> MessageIds { get; } = [];
        private Dictionary<Guid, HiringPolicyResponse> CapturedHiringTurns { get; } = [];
        public Harness(string response, bool missingBusiness = false, HiringPolicyResponse? hiringPolicy = null)
        {
            Model = new FakeModel(response);
            Agent = NewAgent();
            var runtime = new AgentTestRuntime()
                .RegisterCapability<ReadChiefLeadershipRequest, ChiefLeadershipSnapshot>(ChiefLeadershipCapabilities.Read,
                    (_, _) => Task.FromResult(new ChiefLeadershipSnapshot(0, null, [], [], false, false, Guid.Empty, null, "test")))
                .RegisterCapability<PresentChiefFocusRequest, PresentedChiefFocus>(ChiefLeadershipCapabilities.Present, (request, _) =>
                {
                    if (FailQuestions) throw new PlatformCapabilityException(ChiefLeadershipCapabilities.Present,
                        PlatformCapabilityErrorCode.Unavailable, "Question service is temporarily unavailable.", retryable: true);
                    Decisions[request.IdempotencyKey] = new(request.ConversationId, null, request.MessageId,
                        "Where would you like the company to focus first?", request.Domains.Select(x => new RequestUserInputOption(x.Id, x.Label, x.Description)).ToArray(),
                        request.Domains[0].Id, request.IdempotencyKey);
                    foreach (var domain in request.Domains)
                        Todos[$"leadership-coverage:{request.ProfileKey}:{domain.Id}:personal-todo"] = JsonSerializer.SerializeToElement(new { domain.Id });
                    return Task.FromResult(new PresentedChiefFocus(Guid.NewGuid(), request.MessageId, 0));
                })
                .RegisterCapability<AgentOperatingStateReadRequest, AgentOperatingStateReadResponse>(PlatformCapabilities.AgentOperatingStateRead,
                    (request, _) => Task.FromResult(new AgentOperatingStateReadResponse(States.GetValueOrDefault(request.StateKey))))
                .RegisterCapability<AgentOperatingStateWriteRequest, AgentOperatingStateResponse>(PlatformCapabilities.AgentOperatingStateWrite, (request, _) =>
                {
                    if (FailFocusStateWrites && request.StateKey.StartsWith("chief.onboarding-focus:"))
                        throw new PlatformCapabilityException(PlatformCapabilities.AgentOperatingStateWrite,
                            PlatformCapabilityErrorCode.Unavailable, "State service is temporarily unavailable.", retryable: true);
                    if (States.TryGetValue(request.StateKey, out var existing)) return Task.FromResult(existing);
                    var now = DateTimeOffset.UtcNow;
                    var state = new AgentOperatingStateResponse(Guid.NewGuid(), request.StateKey, request.SchemaId, request.SchemaVersion,
                        request.Status, request.SourceRevisions, request.ConditionCodes, request.DecisionFingerprint,
                        request.OpenCommitmentCorrelations, request.AttentionReviewId, request.Payload, 1, now, now);
                    States[request.StateKey] = state;
                    return Task.FromResult(state);
                })
                .RegisterCapability<SendCommunicationMessageRequest, JsonElement>(ChiefOfStaffProfile.SendCommunicationMessageCapability, (request, _) =>
                {
                    Messages[request.IdempotencyKey] = request.Content;
                    if (!MessageIds.TryGetValue(request.IdempotencyKey, out var id)) MessageIds[request.IdempotencyKey] = id = Guid.NewGuid();
                    return Task.FromResult(JsonSerializer.SerializeToElement(new { id }));
                })
                .RegisterCapability<RequestUserInputRequest, RequestUserInputResponse>(ChiefOfStaffProfile.RequestUserInputCapability, (request, _) =>
                {
                    if (FailQuestions)
                        throw new PlatformCapabilityException(ChiefOfStaffProfile.RequestUserInputCapability,
                            PlatformCapabilityErrorCode.Unavailable, "Question service is temporarily unavailable.", retryable: true);
                    Decisions[request.IdempotencyKey] = request;
                    return Task.FromResult(new RequestUserInputResponse(Guid.NewGuid()));
                })
                .RegisterCapability<JsonElement, JsonElement>("work.personal-todo.read.v1", (_, _) => Task.FromResult(JsonSerializer.SerializeToElement(new { boards = Array.Empty<object>() })))
                .RegisterCapability<JsonElement, JsonElement>("work.personal-todo.add.v1", (request, _) =>
                {
                    Todos[request.GetProperty("idempotencyKey").GetString()!] = request;
                    return Task.FromResult(JsonSerializer.SerializeToElement(new { id = Guid.NewGuid() }));
                })
                .RegisterCapability<CompleteAgentOnboardingRequest, CompleteAgentOnboardingResponse>(AgentLifecycleCapabilities.CompleteOnboarding, (_, _) =>
                {
                    Completions++;
                    return Task.FromResult(new CompleteAgentOnboardingResponse(true, DateTimeOffset.UtcNow));
                });
            if (!missingBusiness)
                runtime.RegisterCapability<JsonElement, BusinessProfileResponse>(PlatformCapabilities.BusinessProfileRead, (_, _) => Task.FromResult(new BusinessProfileResponse(
                    OrganizationId, "Example", "SaaS", "Software", "subscription accounting", null, "Validation",
                    [], [], null, [], null, [], [], null, "UTC", 1, 0.2m, new Dictionary<string, ProfileFieldProvenance>())));
            if (hiringPolicy is not null)
            {
                runtime.RegisterCapability<JsonElement, HiringPolicyResponse>(HiringAutonomyCapabilities.Read, (_, _) => Task.FromResult(hiringPolicy));
                runtime.RegisterCapability<CaptureHiringPolicyDecisionRequest, HiringPolicyResponse>(HiringAutonomyCapabilities.CaptureDecision, (request, _) =>
                {
                    if (request.AnswerTurnId is { } previousTurn && CapturedHiringTurns.TryGetValue(previousTurn, out var captured))
                        return Task.FromResult(captured);
                    CapturedHiringAnswers++;
                    var stage = hiringPolicy.SetupStage == "publishers" ? "complete" : "publishers";
                    hiringPolicy = hiringPolicy with { Revision = hiringPolicy.Revision + 1, SetupStage = stage, SetupComplete = stage == "complete" };
                    if (request.AnswerTurnId is { } answerTurn) CapturedHiringTurns[answerTurn] = hiringPolicy;
                    return Task.FromResult(hiringPolicy);
                });
            }
            Runtime = runtime;
            Context = runtime.CreateContext(OrganizationId.ToString("D"), identity: new AgentIdentity(EmployeeId.ToString("D"), "Chief", null, null, null, [], null, null, null));
        }
        public ChiefOfStaffAgent NewAgent() => new(Model, NullLogger<ChiefOfStaffAgent>.Instance,
            new ChiefOfStaffOrchestrator(NullLogger<ChiefOfStaffOrchestrator>.Instance));
        public Task HireAsync() => HireAsync(CancellationToken.None);
        public Task HireAsync(CancellationToken token) => Agent.HandleEventAsync(Event(ChiefOfStaffProfile.OnboardedEvent, EventId,
            new AgentOnboardedEvent(OrganizationId, EmployeeId, Guid.NewGuid(), ConversationId, DateTimeOffset.UtcNow)), Context, token);
        public Task AnswerHiringAsync(string text, Guid? turnId = null) => Agent.HandleEventAsync(
            Event(ChiefOfStaffProfile.UserMessageReceivedEvent, Guid.NewGuid(),
                new UserMessageReceived(Guid.NewGuid(), ConversationId.ToString("D"), Guid.NewGuid().ToString("D"), text, null, turnId ?? Guid.NewGuid())),
            Context, CancellationToken.None);
    }

    private sealed class FakeModel(string response) : IChatClient, IAgentLlmClientFactory
    {
        public string Response { get; set; } = response;
        public string Prompt { get; private set; } = "";
        public int Calls { get; private set; }
        public Exception? Failure { get; set; }
        public bool FailCreation { get; set; }
        public Action? BeforeResponse { get; set; }
        public Task<IChatClient> CreateChatClientAsync(AgentLlmSelection selection, CancellationToken cancellationToken = default)
        {
            if (FailCreation && Failure is not null) throw Failure;
            return Task.FromResult<IChatClient>(this);
        }
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            BeforeResponse?.Invoke();
            if (Failure is not null) throw Failure;
            Prompt = string.Join("\n", messages.Select(x => x.Text));
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Response)));
        }
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
