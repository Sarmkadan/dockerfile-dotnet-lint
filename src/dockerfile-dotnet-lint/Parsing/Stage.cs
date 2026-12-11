namespace DockerfileDotnetLint.Parsing;

/// <summary>
/// One build stage: a <c>FROM</c> instruction and everything up to the next <c>FROM</c>.
/// </summary>
public sealed class Stage
{
    internal Stage(int index, Instruction from, string baseImage, ImageReference image, string? name, Stage? parent, string? platform)
    {
        Index = index;
        From = from;
        BaseImage = baseImage;
        Image = image;
        Name = name;
        Parent = parent;
        Platform = platform;
    }

    /// <summary>Gets the zero-based position of the stage.</summary>
    public int Index { get; }

    /// <summary>Gets the FROM instruction that opens the stage.</summary>
    public Instruction From { get; }

    /// <summary>Gets the base image text after ARG substitution.</summary>
    public string BaseImage { get; }

    /// <summary>Gets the parsed base image. When the stage builds on another stage, this is that stage's image.</summary>
    public ImageReference Image { get; }

    /// <summary>Gets the <c>AS name</c> alias, if any.</summary>
    public string? Name { get; }

    /// <summary>Gets the earlier stage this stage builds on (<c>FROM build AS final</c>), if any.</summary>
    public Stage? Parent { get; }

    /// <summary>
    /// Gets the <c>--platform</c> value after ARG substitution, or the parent's value when this FROM has no flag.
    /// Null when neither sets it. Unresolved variables such as <c>$BUILDPLATFORM</c> are kept verbatim.
    /// </summary>
    public string? Platform { get; }

    /// <summary>Gets the instructions inside the stage, excluding FROM.</summary>
    public List<Instruction> Instructions { get; } = [];

    /// <summary>Gets ARG values visible inside this stage (declared or re-declared global ARGs).</summary>
    public Dictionary<string, string?> Args { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets ENV values set in this stage, including those inherited from a parent stage.</summary>
    public Dictionary<string, string> Env { get; } = new(StringComparer.Ordinal);

    /// <summary>Returns instructions with the given keyword.</summary>
    public IEnumerable<Instruction> OfKind(string keyword) =>
        Instructions.Where(i => string.Equals(i.Keyword, keyword, StringComparison.OrdinalIgnoreCase));

    /// <summary>Returns instructions with the given keyword in this stage and its parent chain.</summary>
    public IEnumerable<Instruction> OfKindInherited(string keyword)
    {
        var chain = new List<Stage>();
        for (var s = this; s is not null; s = s.Parent)
        {
            chain.Insert(0, s);
        }

        return chain.SelectMany(s => s.OfKind(keyword));
    }

    /// <summary>Gets the display name used in diagnostics.</summary>
    public string DisplayName => Name ?? $"#{Index}";
}
