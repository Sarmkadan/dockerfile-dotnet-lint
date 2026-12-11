using System.Xml;
using DockerfileDotnetLint.Dotnet;
using DockerfileDotnetLint.Parsing;

namespace DockerfileDotnetLint.Tests;

public class InputLimitTests
{
    private const long OneMiB = 1024 * 1024;

    private const string DoctypeProject =
        "<!DOCTYPE p [<!ENTITY a \"aaaa\">]>" +
        "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>";

    [Fact]
    public void ProjectInfo_Doctype_IsRejected()
    {
        var xml = "<!DOCTYPE p [<!ENTITY a \"aaaa\">]><p>&a;</p>";
        Assert.Throws<XmlException>(() => ProjectInfo.Parse(xml, "x.csproj"));
    }

    [Fact]
    public void Cli_ProjectWithDoctype_ExitsTwo()
    {
        var dir = CreateTempDir();
        try
        {
            var df = Path.Combine(dir, "Dockerfile");
            var csproj = Path.Combine(dir, "Api.csproj");
            File.WriteAllText(df, "FROM scratch\n");
            File.WriteAllText(csproj, DoctypeProject);

            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            var code = Cli.Run(["check", df, "--project", csproj], stdout, stderr);

            Assert.Equal(2, code);
            Assert.Contains("error:", stderr.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ParseFile_OversizedDockerfile_Throws()
    {
        var dir = CreateTempDir();
        try
        {
            var df = Path.Combine(dir, "Dockerfile");
            WriteSizedFile(df, OneMiB + 1);

            Assert.Throws<InvalidDataException>(() => DockerfileParser.ParseFile(df));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ParseFile_AtLimit_Works()
    {
        var dir = CreateTempDir();
        try
        {
            var df = Path.Combine(dir, "Dockerfile");
            var content = "FROM scratch\n";
            File.WriteAllText(df, content + new string('#', (int)(OneMiB - content.Length)));
            Assert.Equal(OneMiB, new FileInfo(df).Length);

            var parsed = DockerfileParser.ParseFile(df);

            Assert.Single(parsed.Stages);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Cli_OversizedDockerfile_ExitsTwo()
    {
        var dir = CreateTempDir();
        try
        {
            var df = Path.Combine(dir, "Dockerfile");
            WriteSizedFile(df, OneMiB + 1);

            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            var code = Cli.Run(["check", df], stdout, stderr);

            Assert.Equal(2, code);
            Assert.Contains("error:", stderr.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dnl-input-limits-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void WriteSizedFile(string path, long size)
    {
        using var stream = File.Create(path);
        stream.SetLength(size);
    }
}
