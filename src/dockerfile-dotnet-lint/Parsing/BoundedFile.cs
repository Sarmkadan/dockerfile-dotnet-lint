namespace DockerfileDotnetLint.Parsing;

/// <summary>Reads input files whose size is capped, so untrusted files cannot exhaust memory.</summary>
internal static class BoundedFile
{
    /// <summary>
    /// Reads the whole file as text. The size is checked before reading; a file longer than
    /// <paramref name="maxBytes"/> throws <see cref="InvalidDataException"/> and is not read.
    /// </summary>
    public static string ReadAllText(string path, long maxBytes)
    {
        if (new FileInfo(path).Length > maxBytes)
        {
            throw new InvalidDataException($"'{path}' is larger than {maxBytes} bytes; refusing to read.");
        }

        return File.ReadAllText(path);
    }
}
