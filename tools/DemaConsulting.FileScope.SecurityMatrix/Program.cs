using System.Diagnostics;

namespace DemaConsulting.FileScope.SecurityMatrix;

/// <summary>
///     The command line of the security matrix tool: <c>check</c> lints the data, <c>generate</c> draws the heatmaps.
/// </summary>
internal static class Program
{
    /// <summary>The usage text.</summary>
    private const string Usage = """
        Usage:
          SecurityMatrix check <matrix.yaml>
              Checks the matrix: shape, the monotone rule of every row, the tier staircase, explicit exceptions,
              Follow, and spellings. Exit 0 when sound, 1 with every violation listed, 2 when it cannot be read.
          SecurityMatrix generate --matrix <matrix.yaml> --output <folder> [--render] [--split <rows>]
              Writes the Vega-Lite sources heatmap-global*.vl.json (ordering 1, the staircase proof) and
              heatmap-bands*.vl.json (ordering 2, the lookup) to the folder. --split starts a new figure at a section
              boundary when a figure would exceed that many rows. --render also writes a PNG of each, for review,
              with 'dotnet canvasnet render --strict'.
        """;

    /// <summary>
    ///     Runs the tool.
    /// </summary>
    /// <param name="args">The command line.</param>
    /// <returns>The exit code: 0 for success, 1 for violations, 2 for a usage or read error.</returns>
    public static int Main(string[] args)
    {
        try
        {
            return args switch
            {
                ["check", var path] => Check(path),
                ["generate", .. var options] => Generate(options),
                _ => Fail(Usage),
            };
        }
        catch (MatrixException ex)
        {
            return Fail(ex.Message);
        }
    }

    /// <summary>
    ///     Checks a matrix file.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>The exit code.</returns>
    private static int Check(string path)
    {
        var matrix = MatrixLoader.Load(path);
        foreach (var line in MatrixCheck.Summarize(matrix))
        {
            Console.WriteLine(line);
        }

        var problems = MatrixCheck.Run(matrix);
        foreach (var problem in problems)
        {
            Console.Error.WriteLine("security-matrix: " + problem);
        }

        Console.WriteLine(problems.Count == 0 ? "security-matrix: sound" : $"security-matrix: {problems.Count} violation(s)");
        return problems.Count == 0 ? 0 : 1;
    }

    /// <summary>
    ///     Generates the heatmaps.
    /// </summary>
    /// <param name="options">The options after the command.</param>
    /// <returns>The exit code.</returns>
    private static int Generate(string[] options)
    {
        string? matrixPath = null;
        string? output = null;
        var render = false;
        var split = 0;
        var queue = new Queue<string>(options);
        while (queue.Count > 0)
        {
            var option = queue.Dequeue();
            switch (option)
            {
                case "--matrix" when queue.Count > 0:
                    matrixPath = queue.Dequeue();
                    break;
                case "--output" when queue.Count > 0:
                    output = queue.Dequeue();
                    break;
                case "--split" when queue.Count > 0 && int.TryParse(queue.Peek(), out split) && split > 0:
                    queue.Dequeue();
                    break;
                case "--render":
                    render = true;
                    break;
                default:
                    return Fail($"unknown or incomplete option '{option}'\n{Usage}");
            }
        }

        if (matrixPath is null || output is null)
        {
            return Fail(Usage);
        }

        // The generator refuses an unsound matrix (MatrixException, reported by Main as exit code 2) before any file is written
        var figures = HeatmapGenerator.Generate(MatrixLoader.Load(matrixPath), split);
        Directory.CreateDirectory(output);
        foreach (var (fileName, text) in figures)
        {
            var target = Path.GetFullPath(Path.Join(output, fileName));
            File.WriteAllText(target, text);
            Console.WriteLine("wrote " + target);
            if (render && Render(target) != 0)
            {
                return 1;
            }
        }

        return 0;
    }

    /// <summary>
    ///     Renders a figure to a PNG next to it with the CanvasNet tool.
    /// </summary>
    /// <param name="source">The Vega-Lite source.</param>
    /// <returns>The exit code of the renderer.</returns>
    private static int Render(string source)
    {
        var png = source[..^".vl.json".Length] + ".png";
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH")
            ?? throw new MatrixException("--render must run through 'dotnet run' (DOTNET_HOST_PATH names the dotnet host)");
        var info = new ProcessStartInfo(host)
        {
            WorkingDirectory = Path.GetDirectoryName(source)!,
            UseShellExecute = false,
        };
        foreach (var argument in new[] { "canvasnet", "render", source, "-o", png, "--strict" })
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info) ?? throw new MatrixException("cannot start 'dotnet canvasnet'");
        process.WaitForExit();
        Console.WriteLine((process.ExitCode == 0 ? "rendered " : "failed to render ") + png);
        return process.ExitCode;
    }

    /// <summary>
    ///     Reports an error.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <returns>The exit code 2.</returns>
    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }
}
