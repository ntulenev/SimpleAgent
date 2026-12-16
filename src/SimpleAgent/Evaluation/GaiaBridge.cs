using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace SimpleAgent.Evaluation;

/// <summary>Runs the dataset and official scorer adapter without a shell.</summary>
internal static class GaiaBridge
{
    internal static async Task<T> InvokeAsync<T>(string action, string? path, object? input, CancellationToken token)
    {
        var info = new ProcessStartInfo("python")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false)
        };
        info.Environment.Remove("OPENAI_API_KEY");
        info.ArgumentList.Add("-I");
        info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Evaluation", "gaia_bridge.py"));
        info.ArgumentList.Add(action);
        if (path is not null)
        {
            info.ArgumentList.Add(path);
        }

        using var process = new Process { StartInfo = info };
        try
        {
            process.Start();
        }
        catch (Win32Exception error)
        {
            throw new IOException("GAIA evaluation requires Python 3 on PATH. See the README.", error);
        }

        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(token);
            var stderr = process.StandardError.ReadToEndAsync(token);
            if (input is not null)
            {
                await process.StandardInput.WriteAsync(JsonSerializer.Serialize(input).AsMemory(), token);
            }

            process.StandardInput.Close();
            await process.WaitForExitAsync(token);
            string errors = await stderr;
            string output = await stdout;
            if (process.ExitCode != 0)
            {
                throw new InvalidDataException(errors.Trim());
            }

            return JsonSerializer.Deserialize<T>(output) ?? throw new InvalidDataException("Missing GAIA output.");
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }
}
