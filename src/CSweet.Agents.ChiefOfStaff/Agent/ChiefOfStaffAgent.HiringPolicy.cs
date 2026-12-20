using System.Text.Json;
using Microsoft.Extensions.Logging;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;
using CSweet.Agents.ChiefOfStaff.Contracts;
using CSweet.Agents.ChiefOfStaff.Profiles;

namespace CSweet.Agents.ChiefOfStaff.Agent;

public sealed partial class ChiefOfStaffAgent
{
    internal static async Task<string> ReadHiringInstructionsAsync(AgentRuntimeContext context, CancellationToken token)
    {
        try
        {
            var policy = await context.Platform.InvokeAsync<object, HiringPolicyResponse>(HiringAutonomyCapabilities.Read, new { }, token);
            if (policy.SetupComplete && policy.Settings.Mode == HiringSelectionMode.Automatic)
                return $"Live platform hiring policy: Automatic hiring; authority {policy.Settings.AutomaticLevel}; publishers {policy.Settings.Publishers}. " +
                    "Once the owner chooses a focus and a leadership gap is supported, upsert the recommendation and let the deterministic runtime hire within this policy. " +
                    "C-Sweet rates access and returns the effective hiring mode per candidate. Never infer risk from the title or publisher. " +
                    "When the platform requires review, recommend the candidate and explain the recorded access reason. Never change the threshold. " +
                    "Do not ask whether to proceed, move to Marketplace, review candidates, or confirm an eligible automatic hire. " +
                    "Do not claim completion before the platform reports it. A real configuration or authority blocker needs only the missing input, not renewed hiring approval.";
            if (policy.SetupComplete && policy.Settings.Mode == HiringSelectionMode.ChooseCandidates)
                return "Live platform hiring policy: the owner chooses candidates. Describe the role and present the eligible candidates. Leave the selection and hiring decision to the owner.";
            return "Live platform hiring policy: owner candidate review is required. Select a supported staffing recommendation without asking whether to open Marketplace; the runtime supplies the review action.";
        }
        catch (PlatformCapabilityException)
        {
            return "Live hiring policy is unavailable. Do not infer automatic hiring authority from conversation or memory.";
        }
    }

    internal static string ReadCurrentUserMessage(UserMessageReceived incoming)
    {
        return incoming.CurrentMessageContent?.Trim() ?? incoming.Context?.GetValueOrDefault("currentUserMessage")?.Trim() ?? CurrentText(incoming.Message);
    }

    private static string CurrentText(string message)
    {
        // Compatibility with platforms that wrap the message but do not send its
        // separate field. Only the final current-message block controls setup.
        const string opening = "<current_user_message>";
        const string closing = "</current_user_message>";
        var text = message.Trim();
        var start = text.LastIndexOf(opening, StringComparison.Ordinal);
        if (start >= 0 && text.EndsWith(closing, StringComparison.Ordinal))
            return text[(start + opening.Length)..^closing.Length].Trim();
        const string contextEnd = "</platform_interaction_context>";
        if (text.StartsWith("<platform_interaction_context>", StringComparison.Ordinal) &&
            text.IndexOf(contextEnd, StringComparison.Ordinal) is var end && end >= 0)
            return text[(end + contextEnd.Length)..].Trim();
        return text;
    }

    private async Task<bool> BeginHiringPolicySetupAsync(Guid conversationId, AgentRuntimeContext context, CancellationToken token)
    {
        HiringPolicyResponse policy;
        try { policy = await context.Platform.InvokeAsync<object, HiringPolicyResponse>(HiringAutonomyCapabilities.Read, new { }, token); }
        catch (PlatformCapabilityException) { return false; } // Older platforms retain their existing onboarding.
        if (policy.SetupComplete) return false;
        await AskHiringPolicyQuestionAsync(conversationId, policy, context, token);
        return true;
    }

    public override Task<DelegationIntent> ClassifyDelegationIntentAsync(CommunicationMessageReceivedEvent incoming,
        AgentRuntimeContext context, CancellationToken token)
    {
        var text = incoming.Context?.GetValueOrDefault("currentUserMessage")?.Trim() ?? CurrentText(incoming.Message);
        return IsHiringPolicyAnswer(text) || IsHiringPolicyChangeRequest(text) ||
            text.TrimEnd('.').Equals("Pause proactive leadership", StringComparison.OrdinalIgnoreCase) ||
            text.TrimEnd('.').Equals("Resume proactive leadership", StringComparison.OrdinalIgnoreCase)
            ? Task.FromResult(new DelegationIntent("Other", null, null, null, null))
            : base.ClassifyDelegationIntentAsync(incoming, context, token);
    }

    internal static bool IsHiringPolicyChangeRequest(string text)
    {
        text = text.Trim().Replace('’', '\'');
        // A question about policy is informational. Do not open setup from quoted history,
        // an answer's presentation text, or the assistant's response.
        foreach (var prefix in new[] { "please ", "you can just ", "you can ", "i want you to ", "i'd like you to ",
            "let's ", "i want to ", "i would like to ", "can you ", "could you ", "would you " })
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { text = text[prefix.Length..]; break; }
        if (new[] { "automatically hire", "hire automatically", "hire your recommended candidates automatically", "automatic hiring", "stop automatic hiring",
            "recommend candidates", "ask me before each hire", "ask me before hiring", "review each hire", "let me choose candidates",
            "choose candidates", "i'll choose the candidates" }.Any(s => text.StartsWith(s, StringComparison.OrdinalIgnoreCase))) return true;
        return new[] { "change ", "update ", "set ", "switch " }.Any(s => text.StartsWith(s, StringComparison.OrdinalIgnoreCase))
            && (text.Contains("hiring", StringComparison.OrdinalIgnoreCase) || text.Contains("candidates", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsHiringPolicyAnswer(string text) => text.Split('\n', 2)[0].TrimEnd() is
        "Decision: " + HiringRiskChoice.Prompt or "Decision: How should I help with hiring?" or "Decision: How much automatic hiring authority should I have?" or
        "Decision: Which publishers should I consider for hiring?" or "Decision: What automatic hiring cost limits should I use?" or
        "Decision: Which permissions may new hiring packages request?";

    private sealed record HiringPolicyAnswerResult(Guid? QuestionMessageId,
        string Acknowledgment = "Your hiring preferences are saved.");

    private async Task<HiringPolicyAnswerResult?> HandleHiringPolicyAnswerAsync(Guid conversationId, Guid turnId, string text,
        AgentRuntimeContext context, CancellationToken token)
    {
        var change = IsHiringPolicyChangeRequest(text);
        if (turnId == Guid.Empty || !(change || IsHiringPolicyAnswer(text))) return null;
        HiringPolicyResponse policy;
        try
        {
            policy = await context.Platform.InvokeAsync<object, HiringPolicyResponse>(HiringAutonomyCapabilities.Read, new { }, token);
            try { policy = await context.Platform.InvokeAsync<CaptureHiringPolicyDecisionRequest, HiringPolicyResponse>(
                    HiringAutonomyCapabilities.CaptureDecision, new(Guid.Empty, policy.Revision, turnId), token);
            }
            catch (PlatformCapabilityException exception) when (change && exception.Code == PlatformCapabilityErrorCode.ValidationFailed)
            {
                return new(await AskHiringPolicyQuestionAsync(conversationId, policy with { SetupStage = "mode" }, context, token, turnId.ToString("N")));
            }
        }
        catch (PlatformCapabilityException exception) when (exception.Code is PlatformCapabilityErrorCode.ValidationFailed or PlatformCapabilityErrorCode.Conflict)
        {
            // The platform could not bind this answer to the current authorized decision.
            // Do not create another wizard or report a successful save from presentation text.
            return new(null, "That hiring choice is no longer current. Your preferences were not changed.");
        }
        catch (PlatformCapabilityException exception) when (exception.Retryable != true)
        {
            return new(null, "I couldn’t verify that hiring change. Open Chief hiring settings to review or update the saved policy.");
        }
        if (!policy.SetupComplete) return new(await AskHiringPolicyQuestionAsync(conversationId, policy, context, token));
        if (change) return new(null, policy.Settings.Mode switch {
            HiringSelectionMode.Automatic when HiringRiskChoice.Ceiling(policy.Settings.AutomaticLevel) is { } limit =>
                $"I’ll hire automatically up to {limit} risk and recommend higher or unclassified access for your review.",
            HiringSelectionMode.Automatic => $"Automatic hiring is active with {policy.Settings.AutomaticLevel} authority.",
            HiringSelectionMode.ChooseCandidates => "You’ll choose candidates yourself. I’ll show you the eligible options.",
            _ => "I’ll recommend candidates and wait for your approval before hiring." });
        else
        {
            var operating = await _orchestrator.AssembleContextAsync(context, token);
            var focus = await BeginFocusOnboardingAsync(conversationId,
                operating, BusinessOperatingProfiles.Resolve(Settings), context, token, turnId);
            // Only this answer's own question message can complete its turn. Later settings
            // changes acknowledge the save without reopening focus or reusing an older turn.
            return new(focus.AnswerTurnId == turnId ? focus.MessageId : null);
        }
    }

    private static async Task<Guid> AskHiringPolicyQuestionAsync(Guid conversationId, HiringPolicyResponse policy,
        AgentRuntimeContext context, CancellationToken token, string? retry = null)
    {
        var (prompt, options, recommended) = policy.SetupStage switch
        {
            "level" => (HiringRiskChoice.Prompt, HiringRiskChoice.Options.Select(choice =>
                new RequestUserInputOption(choice.Id, choice.Label, choice.Description,
                    "I’ll recommend anyone above your limit or with unclassified access for your review. Your budget and mandatory approvals still apply.")).ToList(), "medium"),
            "publishers" => ("Which publishers should I consider for hiring?", new List<RequestUserInputOption>
            {
                new("prefer", "Prefer first-party", "I’d look for a suitable C-Sweet agent first.",
                    "If I couldn’t find a good match there, I could still consider other publishers for your team."),
                new("first", "First-party only", "I’d consider only agents from C-Sweet.",
                    "If another publisher had a better match for your role, I’d leave that candidate out."),
                new("best", "Best fit", "I’d look for the closest match to your role across publishers.",
                    "I could pick an agent from another publisher even when C-Sweet has a candidate.")
            }, "prefer"),
            "costs" => ("What automatic hiring cost limits should I use?", new List<RequestUserInputOption>
            {
                new("free", "Free agents only", "I’d only hire agents with a package price of $0.",
                    "I couldn’t commit you to a paid package through automatic hiring."),
                new("skip", "Keep recommending", "I’d keep bringing candidates to you for review.",
                    "You’d approve each hire and could set a hiring budget later.")
            }, "free"),
            "permissions" => ("Which permissions may new hiring packages request?", new List<RequestUserInputOption>
            {
                new("none", "No capabilities or network access", "I’d only install new agents that need no special permissions or network access.",
                    "If you wanted an agent that needed access to a tool or website, I couldn’t install it automatically."),
                new("existing", "Permissions already approved here", "I’d stay within the access your active agents already have.",
                    "A new hire could use tools or network connections you’ve allowed here. I couldn’t introduce a new kind of access."),
                new("skip", "Keep recommending", "I’d keep bringing candidates to you for review.",
                    "You’d approve each hire and could choose access limits later in settings.")
            }, "none"),
            _ => ("How should I help with hiring?", new List<RequestUserInputOption>
            {
                new("recommend", "Recommend candidates", "I’d recommend someone for each role.",
                    "You’d review my pick and decide whether to hire them."),
                new("choose", "Choose candidates yourself", "I’d explain the role and show you matching candidates.",
                    "You’d compare the candidates and choose who to hire."),
                new("automatic", "Automatic hiring", "I could hire the leaders I recommend and fill approved team roles.",
                    "You’d choose the maximum security risk next. Then I could make eligible hires without asking about each one.")
            }, "recommend")
        };
        var key = $"hiring-policy:{policy.InstallationId:N}:{policy.SetupStage}:{policy.Revision}:{retry}";
        var opening = policy.SetupStage == "mode"
            ? retry is null ? "Before we choose the company’s focus, let’s agree on how I should help with hiring. I’ll recommend candidates unless you choose another mode."
                : "Choose how you’d like me to handle hiring."
            : policy.SetupStage == "level"
                ? "C-Sweet rates the access each agent needs. I’ll hire within your limit and bring higher or unclassified risks to you for review."
            : policy.SetupStage == "costs"
                ? "Choose free agents only, or tell me your limits—for example: 10 USD per hire, 100 USD total. You can also set exact limits in Chief hiring settings."
                : "Let’s finish your hiring preferences.";
        var id = await SendCommunicationMessageAsync(conversationId, opening, key, context, token);
        _ = await context.Platform.InvokeAsync<RequestUserInputRequest, RequestUserInputResponse>(
            ChiefOfStaffProfile.RequestUserInputCapability,
            new(conversationId, null, id, prompt, options, recommended, key), token);
        return id;
    }

    private async Task RecoverApprovedHiringAsync(AgentRuntimeContext context, CancellationToken token)
    {
        await RunResourceChangeAsync(Guid.Empty, () => ReconcileApprovedHiringAsync(context, token), context, token);
    }

    private async Task ReconcileApprovedHiringAsync(AgentRuntimeContext context, CancellationToken token)
    {
        var plans = await context.Platform.ReadResourceChangesAsync(new ResourceChangeReadRequest(Statuses: ["Approved"]), token);
        foreach (var plan in plans.Requests.Take(100))
            await RunResourceChangeAsync(plan.Id, () => ReconcileApprovedResourceChangeAsync(plan, context, token), context, token);
        var backlog = await context.Platform.ListHiringRecommendationsAsync(token);
        foreach (var recommendation in backlog.Recommendations.Where(x => x.FulfilledHeadcount < x.Headcount).Take(100))
            _ = await PrepareHiringCandidateAsync(recommendation.Id, context, token);
    }

    private sealed record HiringReview(string? Reason = null);

    private async Task<HiringReview?> PrepareHiringCandidateAsync(Guid recommendationId, AgentRuntimeContext context, CancellationToken token)
    {
        var comparing = false;
        try
        {
            var selected = await context.Platform.InvokeAsync<SelectHiringCandidateRequest, HiringCandidateSelectionResponse>(
                HiringAutonomyCapabilities.SelectCandidate, new(recommendationId), token);
            if (selected.Brief is { } brief)
            {
                comparing = true;
                if (brief.Question is null || brief.Answer is not null)
                {
                    var decision = await CompareCandidatesAsync(brief, context, token);
                    selected = await context.Platform.InvokeAsync<SelectHiringCandidateRequest, HiringCandidateSelectionResponse>(
                        HiringAutonomyCapabilities.SelectCandidate, new(recommendationId) { Decision = decision }, token);
                }
                if (selected.Brief is { } pending)
                {
                    if (pending is { DispatchKey: { } key, PlanAuthorId: { } author, Question: { } question })
                        await context.Platform.Communication.SendDirectAgentMessageAsync(author,
                            $"{pending.Title} — {pending.ProjectGoal ?? pending.Objective}\n\n{question}", key, token);
                    return selected.Mode == HiringSelectionMode.RecommendCandidates ? new() : null;
                }
            }
            // The platform may downgrade this candidate after comparison even while automatic hiring is active.
            if (selected.Mode == HiringSelectionMode.RecommendCandidates)
                return new(selected.Candidate?.AccessAssessment is null ? null : selected.Rationale);
            if (selected.Mode == HiringSelectionMode.Automatic && selected.Candidate is not null)
            {
                var result = await context.Platform.InvokeAsync<SubmitDelegatedHireRequest, DelegatedHireResponse>(
                    HiringAutonomyCapabilities.Submit, new(recommendationId), token);
                if (result.Status is "Succeeded" or "Starting" or "Queued" or "Building" or "CompletingHire") return null;
            }
        }
        catch (PlatformCapabilityException) when (!comparing) { /* Existing recommendations retain their marketplace action. */ }
        return new();
    }
}
