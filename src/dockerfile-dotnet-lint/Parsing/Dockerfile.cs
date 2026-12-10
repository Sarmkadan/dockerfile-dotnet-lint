namespace DockerfileDotnetLint.Parsing;

/// <summary>
/// A parsed Dockerfile.
/// </summary>
public sealed class Dockerfile
{
    internal Dockerfile(string path, IReadOnlyList<Instruction> instructions, IReadOnlyList<Stage> stages,
        IReadOnlyDictionary<string, string?> globalArgs, IReadOnlyList<ParseError> errors)
    {
        Path = path;
        Instructions = instructions;
        Stages = stages;
        GlobalArgs = globalArgs;
        Errors = errors;
    }

    /// <summary>Gets the path the Dockerfile was read from (or a label for in-memory input).</summary>
    public string Path { get; }

    /// <summary>Gets all instructions in file order.</summary>
    public IReadOnlyList<Instruction> Instructions { get; }

    /// <summary>Gets the build stages in file order.</summary>
    public IReadOnlyList<Stage> Stages { get; }

    /// <summary>Gets ARGs declared before the first FROM with their default values.</summary>
    public IReadOnlyDictionary<string, string?> GlobalArgs { get; }

    /// <summary>Gets recoverable problems found while parsing.</summary>
    public IReadOnlyList<ParseError> Errors { get; }

    /// <summary>Gets the stage that produces the final image, if any.</summary>
    public Stage? FinalStage => Stages.Count > 0 ? Stages[^1] : null;

    /// <summary>Finds a stage by alias (case-insensitive) or numeric index.</summary>
    public Stage? FindStage(string nameOrIndex)
    {
        var byName = Stages.FirstOrDefault(s => string.Equals(s.Name, nameOrIndex, StringComparison.OrdinalIgnoreCase));
        if (byName is not null)
        {
            return byName;
        }

        return int.TryParse(nameOrIndex, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var i)
            && i < Stages.Count ? Stages[i] : null;
    }
}

/// <summary>A recoverable parse problem.</summary>
public sealed record ParseError(int Line, string Message);
