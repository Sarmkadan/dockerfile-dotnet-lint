namespace DockerfileDotnetLint.Rules;

/// <summary>The built-in rule set.</summary>
public static class RuleRegistry
{
    /// <summary>Gets all built-in rules ordered by id.</summary>
    public static IReadOnlyList<IDockerRule> All { get; } = new IDockerRule[]
    {
        new SdkInFinalStageRule(),
        new TagTfmMismatchRule(),
        new CopyBeforeRestoreRule(),
        new MissingUserRule(),
        new RootUserRule(),
        new DigestPinningRule(),
        new FloatingTagRule(),
        new DotnetEnvHardeningRule(),
        new HealthcheckToolRule(),
        new PortMismatchRule(),
        new SelfContainedBaseRule(),
        new AddInsteadOfCopyRule(),
    }.OrderBy(r => r.Id, StringComparer.Ordinal).ToList();

    /// <summary>Finds a rule by id (case-insensitive).</summary>
    public static IDockerRule? Find(string id) =>
        All.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
}
