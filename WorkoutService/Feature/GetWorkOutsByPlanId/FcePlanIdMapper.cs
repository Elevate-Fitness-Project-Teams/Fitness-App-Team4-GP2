namespace WorkoutService.Feature.GetWorkOutsByPlanId
{
    /// <summary>
    /// Translates an FCE plan ID ("{goal}-{weak|normal|hard}", e.g. "lose-weight-hard")
    /// into the goal name this service stores on WorkoutPlan.Goal ("LoseWeight").
    /// </summary>
    public static class FcePlanIdMapper
    {
        private static readonly Dictionary<string, string> GoalsByPrefix = new(StringComparer.OrdinalIgnoreCase)
        {
            ["lose-weight"] = "LoseWeight",
            ["get-fitter"] = "GetFitter",
            ["gain-weight"] = "GainWeight",
            ["gain-more-flexible"] = "GainMoreFlexible",
            ["learn-the-basic"] = "LearnTheBasic",
        };

        private static readonly string[] StatusSuffixes = { "-weak", "-normal", "-hard" };

        public static bool TryGetGoal(string? planId, out string goal)
        {
            goal = string.Empty;
            if (string.IsNullOrWhiteSpace(planId))
                return false;

            var suffix = StatusSuffixes.FirstOrDefault(s => planId.EndsWith(s, StringComparison.OrdinalIgnoreCase));
            if (suffix is null)
                return false;

            var prefix = planId[..^suffix.Length];
            if (!GoalsByPrefix.TryGetValue(prefix, out var found))
                return false;

            goal = found;
            return true;
        }
    }
}
