namespace IronLock.Shared.Tests;

internal static class TestState
{
    public static State Create()
    {
        var state = new State();
        var social = BuiltInPresets.SocialDefault();
        state.Profiles[0] = social with { Id = state.Profiles[0].Id };
        return state;
    }
}
