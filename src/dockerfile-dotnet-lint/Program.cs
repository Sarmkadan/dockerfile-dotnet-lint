using DockerfileDotnetLint;

try
{
    Console.OutputEncoding = new System.Text.UTF8Encoding(false);
}
catch (IOException)
{
    // The host refused to change the console encoding (no console attached); keep the default.
}

return Cli.Run(args, Console.Out, Console.Error);
