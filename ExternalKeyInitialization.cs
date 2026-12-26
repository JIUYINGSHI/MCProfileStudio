using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace McProfileStudio;

internal static partial class ExternalKeyInitialization
{
    public static FileStream ClaimInstance(string instance)
    {
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(instance.ToUpperInvariant())));
        var lease = Path.Combine(Path.GetTempPath(), $"fangxu-key-scan-{id}.lock");
        try
        {
            return new FileStream(lease, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33)
        {
            throw new InvalidOperationException("这个实例正在进行键位初始化。请等本次读取完成。", error);
        }
    }

    public static async Task<Dictionary<string, string>> ReadAsync(InstalledClientLaunch launch, string java,
        CancellationToken cancellationToken)
    {
        var temporary = Directory.CreateTempSubdirectory("fangxu-keys-").FullName;
        try
        {
            var source = Path.Combine(temporary, "ExternalKeyReader.java");
            using (var input = typeof(ExternalKeyInitialization).Assembly.GetManifestResourceStream("ExternalKeyReader.java")!)
            using (var output = File.Create(source))
                await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);

            var clientJava = launch.Loader == "Forge"
                ? InstalledClientLaunch.FindJava(launch.Instance, 17) ??
                  InstalledClientLaunch.FindJava(Path.GetDirectoryName(Path.GetDirectoryName(java))!, 17) ?? java
                : java;
            var gameStart = StartInfo(clientJava, launch.Instance);
            gameStart.Environment["ALSOFT_DRIVERS"] = "null";
            gameStart.ArgumentList.Add("-agentlib:jdwp=transport=dt_socket,server=y,suspend=n,address=127.0.0.1:0");
            if (launch.Arguments.Sum(arg => QuoteJavaArgument(arg).Length + 1) < 28_000)
            {
                foreach (var argument in launch.Arguments) gameStart.ArgumentList.Add(argument);
            }
            else
            {
                var arguments = Path.Combine(temporary, "client.args");
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                var encoding = Encoding.GetEncoding((int)GetACP(), EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
                await File.WriteAllLinesAsync(arguments, launch.Arguments.Select(QuoteJavaArgument), encoding, cancellationToken)
                    .ConfigureAwait(false);
                gameStart.ArgumentList.Add("@" + arguments);
            }
            var endpoint = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            var gameError = new StringBuilder();
            var gameLog = new Queue<string>();
            cancellationToken.ThrowIfCancellationRequested();
            using var client = await Task.Factory.StartNew(() => PrivateDesktopClient.Start(gameStart), cancellationToken,
                TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(false);
            var game = client.Process;
            var outputPump = DrainAsync(client.Output, line =>
            {
                if (Regex.Match(line, @"^Listening for transport dt_socket at address: (\d+)$") is { Success: true } match)
                    endpoint.TrySetResult(int.Parse(match.Groups[1].Value));
                else if (!string.IsNullOrWhiteSpace(line))
                    lock (gameLog)
                    {
                        gameLog.Enqueue(line.Length > 500 ? line[..500] : line);
                        if (gameLog.Count > 12) gameLog.Dequeue();
                    }
            });
            var errorPump = DrainAsync(client.Error, line =>
            {
                if (!string.IsNullOrWhiteSpace(line))
                    lock (gameError)
                        if (gameError.Length < 3000) gameError.AppendLine(line);
            });
            using var watchdog = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            watchdog.CancelAfter(TimeSpan.FromMinutes(3));
            try
            {
                var finished = game.WaitForExitAsync(watchdog.Token);
                var portReady = endpoint.Task.WaitAsync(watchdog.Token);
                if (await Task.WhenAny(portReady, finished).ConfigureAwait(false) == finished)
                    throw Failure(gameError, "客户端在初始化前退出");

                using var reader = new Process { StartInfo = StartInfo(java, temporary) };
                reader.StartInfo.RedirectStandardInput = true;
                foreach (var arg in new[] { "--add-modules", "jdk.jdi", source,
                    (await portReady.ConfigureAwait(false)).ToString(), launch.Loader })
                    reader.StartInfo.ArgumentList.Add(arg);
                if (!reader.Start()) throw new IOException("无法启动外部键位读取器。");
                var captured = reader.StandardOutput.ReadToEndAsync();
                var diagnostic = reader.StandardError.ReadToEndAsync();
                try
                {
                    // Prepare the Java reader during startup, but defer JVM inspection until
                    // the client has stitched its textures and Mod entry points have run.
                    while (!reader.HasExited && !ClientResourcesLoaded(launch.Instance, game.StartTime.ToUniversalTime()))
                    {
                        watchdog.Token.ThrowIfCancellationRequested();
                        if (game.HasExited) throw Failure(gameError, "客户端在初始化前退出\n" + RecentGameLog(gameLog));
                        await Task.Delay(300, watchdog.Token).ConfigureAwait(false);
                    }
                    if (!reader.HasExited)
                    {
                        try
                        {
                            reader.StandardInput.BaseStream.WriteByte((byte)'\n');
                            reader.StandardInput.BaseStream.Flush();
                            reader.StandardInput.Close();
                        }
                        catch (IOException) when (reader.HasExited) { }
                    }
                    await reader.WaitForExitAsync(watchdog.Token).ConfigureAwait(false);
                    if (reader.ExitCode != 0)
                    {
                        var problem = "无法读取客户端键位。\n" + (await diagnostic.ConfigureAwait(false)).Trim();
                        if (game.HasExited) problem += $"\n客户端退出代码：{game.ExitCode}";
                        problem += "\n" + RecentGameLog(gameLog);
                        throw Failure(gameError, problem);
                    }
                }
                finally
                {
                    if (!reader.HasExited)
                    {
                        try { reader.Kill(); }
                        catch (InvalidOperationException) when (reader.HasExited) { }
                        await reader.WaitForExitAsync().ConfigureAwait(false);
                    }
                }
                var options = ParseSnapshot(await captured.ConfigureAwait(false));
                if (!await WaitForClientExitAsync(game).ConfigureAwait(false))
                    throw new IOException("客户端未正常退出，键位仍未写入。");
                if (game.ExitCode != 0 || !ExitedCleanly(launch.Instance, game.StartTime.ToUniversalTime()))
                    throw Failure(gameError, "客户端异常退出，键位仍未写入\n" + RecentGameLog(gameLog));
                return options;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("客户端初始化超时，键位仍未写入。");
            }
            finally
            {
                if (!game.HasExited)
                {
                    // Only the process this operation created is eligible for cleanup on failure.
                    try
                    {
                        game.Kill();
                        await game.WaitForExitAsync().ConfigureAwait(false);
                    }
                    catch (InvalidOperationException) when (game.HasExited) { }
                    catch (System.ComponentModel.Win32Exception error)
                    {
                        AppLog.Error("无法结束本次初始化启动的客户端", error);
                    }
                }
                if (game.HasExited)
                {
                    try { await Task.WhenAll(outputPump, errorPump).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
                    catch (TimeoutException) { }
                    catch (IOException) { }
                }
            }
        }
        finally
        {
            try { Directory.Delete(temporary, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task DrainAsync(StreamReader reader, Action<string> consume)
    {
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line) consume(line);
    }

    private static Dictionary<string, string> ParseSnapshot(string output)
    {
        var snapshot = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var split = line.IndexOf(':');
            if (split <= 0) continue;
            var name = line[..split];
            var value = line[(split + 1)..];
            if (IsRegistryOption(name, value))
                snapshot[name] = value;
        }
        if (!MinecraftConfig.HasInitializedClientOptions(snapshot) || !snapshot.ContainsKey("key_key.jump"))
            throw new IOException("外部读取未返回完整的客户端键位表。");
        return snapshot;
    }

    internal static bool IsRegistryOption(string name, string? value) =>
        value != null && (name == "lang" ? Regex.IsMatch(value, "^[a-zA-Z0-9_]{2,24}$") :
            name.StartsWith("key_", StringComparison.Ordinal) && !name.Contains(':') &&
            !name.Any(char.IsControl) && MinecraftKeyCodes.IsValid(value));

    internal static Dictionary<string, string> Apply(InstalledClientLaunch launch, Dictionary<string, string> snapshot,
        IReadOnlyDictionary<string, string> changes)
    {
        var current = MinecraftConfig.ReadOptions(launch.Instance);
        var updates = snapshot.Where(pair => !current.ContainsKey(pair.Key)).ToDictionary(StringComparer.Ordinal);
        foreach (var (name, value) in changes)
            if (snapshot.ContainsKey(name) && name.StartsWith("key_", StringComparison.Ordinal))
                updates[name] = value;
        MinecraftConfig.PatchOptions(launch.Instance, updates, launch.DataVersion);
        return MinecraftConfig.ReadOptions(launch.Instance);
    }

    private static ProcessStartInfo StartInfo(string java, string directory) => new(java)
    {
        WorkingDirectory = directory,
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        StandardOutputEncoding = Encoding.UTF8,
        StandardErrorEncoding = Encoding.UTF8
    };

    private static string QuoteJavaArgument(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    private static IOException Failure(StringBuilder diagnostic, string message)
    {
        lock (diagnostic) return new IOException(message + "。\n" + diagnostic.ToString().Trim());
    }

    private static string RecentGameLog(Queue<string> log)
    {
        lock (log) return string.Join('\n', log);
    }

    private static bool ClientResourcesLoaded(string instance, DateTime started)
    {
        var log = ReadClientLogTail(instance, started);
        return log.Contains("minecraft:textures/atlas/mob_effects.png-atlas", StringComparison.Ordinal)
            && log.Contains("[Render thread/", StringComparison.Ordinal);
    }

    private static bool ExitedCleanly(string instance, DateTime started)
    {
        var log = ReadClientLogTail(instance, started);
        return log.Split('\n').Any(line => line.TrimEnd().EndsWith(": Stopping!", StringComparison.Ordinal)
                    && line.Contains("[Render thread/", StringComparison.Ordinal))
            && !log.Contains("Shutdown failure!", StringComparison.Ordinal);
    }

    private static string ReadClientLogTail(string instance, DateTime started)
    {
        var log = Path.Combine(instance, "logs", "latest.log");
        try
        {
            if (File.GetLastWriteTimeUtc(log) < started) return "";
            using var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.Seek(Math.Max(0, stream.Length - 512_000), SeekOrigin.Begin);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (IOException) { return ""; }
        catch (UnauthorizedAccessException) { return ""; }
    }

    private static async Task<bool> WaitForClientExitAsync(Process game)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try { await game.WaitForExitAsync(timeout.Token).ConfigureAwait(false); return true; }
        catch (OperationCanceledException) { return false; }
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint GetACP();
}
