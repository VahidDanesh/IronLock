namespace IronLock.Shared;

// Study mode is the only IronLock rule that writes a block-all browser policy.
public static class StudyModeLeftovers
{
    public const string ChromiumBlock = "*";
    public const string FirefoxBlock = "*://*/*";

    public static bool IsStudyBlock(string? value) =>
        value is ChromiumBlock or FirefoxBlock;

    public static bool PlanNeedsStudyBlock(EnforcementPlan plan) =>
        plan.Block.Contains(ChromiumBlock);
}
