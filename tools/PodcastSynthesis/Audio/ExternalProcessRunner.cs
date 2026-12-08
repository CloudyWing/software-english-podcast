using System.Diagnostics;

namespace PodcastSynthesis.Audio;

public sealed class ExternalProcessRunner {
    public async Task<byte[]> RunAsync(string executable, IReadOnlyList<string> arguments, ReadOnlyMemory<byte> input, CancellationToken cancellationToken) {
        ProcessStartInfo start = new(executable) {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (string argument in arguments) {
            start.ArgumentList.Add(argument);
        }
        using Process process = new() { StartInfo = start };
        try {
            if (!process.Start()) {
                throw new InvalidOperationException("Could not start ffmpeg.");
            }
            using MemoryStream output = new();
            Task copy = process.StandardOutput.BaseStream.CopyToAsync(output, cancellationToken);
            Task<string> error = process.StandardError.ReadToEndAsync(cancellationToken);
            try {
                await process.StandardInput.BaseStream.WriteAsync(input, cancellationToken).ConfigureAwait(false);
                process.StandardInput.Close();
                await Task.WhenAll(copy, process.WaitForExitAsync(cancellationToken)).ConfigureAwait(false);
            } catch {
                if (!process.HasExited) {
                    process.Kill(true);
                }
                throw;
            }
            string errorText = await error.ConfigureAwait(false);
            if (process.ExitCode != 0) {
                throw new FfmpegException(errorText);
            }
            return output.ToArray();
        } catch (System.ComponentModel.Win32Exception exception) {
            throw new FfmpegException(exception.Message);
        } catch (IOException exception) {
            throw new FfmpegException(exception.Message);
        }
    }
}
