using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Playnite.Scripting
{
    /// <summary>
    /// Runs game, emulator and application scripts. Replaces upstream's
    /// PowerShell runtime: scripts are bash on Linux.
    /// </summary>
    public interface IScriptRuntime : IDisposable
    {
        object Execute(string script, string workDir = null, Dictionary<string, object> variables = null);
        object ExecuteFile(string path, string workDir = null);
        object ExecuteFile(string path, string workDir = null, Dictionary<string, object> variables = null);
        bool IsDisposed { get; }
    }

    public class ScriptRuntimeException : Exception
    {
        public int ExitCode { get; }

        public ScriptRuntimeException(string message, int exitCode) : base(message)
        {
            ExitCode = exitCode;
        }
    }

    /// <summary>
    /// Runs scripts with bash. Upstream passed .NET objects (Game, PlayniteApi...)
    /// into PowerShell; a shell can't take objects, so variables become environment
    /// variables:
    ///   Game            -> PLAYNITE_GAME_ID, _NAME, _INSTALL_DIR, _SOURCE, _PLATFORMS, ...
    ///   Emulator        -> PLAYNITE_EMULATOR_NAME, PLAYNITE_EMULATOR_INSTALL_DIR
    ///   string/number   -> PLAYNITE_UPPER_SNAKE_NAME (SelectedRomFile -> PLAYNITE_SELECTED_ROM_FILE)
    /// A CancellationToken variable ("CancelToken") kills the script's process group.
    /// </summary>
    public class ShellScriptRuntime : IScriptRuntime
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private readonly string name;
        private Process process;

        public bool IsDisposed { get; private set; }

        public ShellScriptRuntime(string runtimeName)
        {
            name = runtimeName;
        }

        public object Execute(string script, string workDir = null, Dictionary<string, object> variables = null)
        {
            var info = CreateStartInfo(workDir, variables);
            info.ArgumentList.Add("-c");
            info.ArgumentList.Add(script);
            return Run(info, variables);
        }

        public object ExecuteFile(string path, string workDir = null)
        {
            return ExecuteFile(path, workDir, null);
        }

        public object ExecuteFile(string path, string workDir = null, Dictionary<string, object> variables = null)
        {
            var info = CreateStartInfo(workDir, variables);
            info.ArgumentList.Add(path);
            return Run(info, variables);
        }

        private static ProcessStartInfo CreateStartInfo(string workDir, Dictionary<string, object> variables)
        {
            var info = new ProcessStartInfo("bash")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = !workDir.IsNullOrEmpty() && Directory.Exists(workDir) ? workDir : Environment.CurrentDirectory
            };

            foreach (var pair in ToEnvironment(variables))
            {
                info.Environment[pair.Key] = pair.Value;
            }

            return info;
        }

        private object Run(ProcessStartInfo info, Dictionary<string, object> variables)
        {
            if (IsDisposed)
            {
                throw new ObjectDisposedException(name);
            }

            var stdout = new StringBuilder();
            var stderr = new StringBuilder();
            process = new Process { StartInfo = info };
            try
            {
                process.OutputDataReceived += (_, e) => { if (e.Data != null) stdout.AppendLine(e.Data); };
                process.ErrorDataReceived += (_, e) => { if (e.Data != null) stderr.AppendLine(e.Data); };
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                CancellationTokenRegistration registration = default;
                if (variables?.Values.OfType<CancellationToken>().FirstOrDefault() is CancellationToken token && token.CanBeCanceled)
                {
                    registration = token.Register(Kill);
                }

                using (registration)
                {
                    process.WaitForExit();
                }

                var output = stdout.ToString().TrimEnd();
                if (process.ExitCode != 0)
                {
                    var error = stderr.ToString().Trim();
                    logger.Error($"Script runtime '{name}' exited with code {process.ExitCode}: {error}");
                    throw new ScriptRuntimeException(error.IsNullOrEmpty() ? $"Script exited with code {process.ExitCode}." : error, process.ExitCode);
                }

                return output.IsNullOrEmpty() ? null : output;
            }
            finally
            {
                process.Dispose();
                process = null;
            }
        }

        private void Kill()
        {
            try
            {
                // Kill the whole tree: play scripts usually start the game as a child.
                process?.Kill(entireProcessTree: true);
            }
            catch (Exception e)
            {
                logger.Warn(e, $"Failed to stop script runtime '{name}'.");
            }
        }

        public static Dictionary<string, string> ToEnvironment(Dictionary<string, object> variables)
        {
            var env = new Dictionary<string, string>();
            if (variables == null)
            {
                return env;
            }

            foreach (var pair in variables)
            {
                switch (pair.Value)
                {
                    case null:
                        break;
                    case Game game:
                        env["PLAYNITE_GAME_ID"] = game.Id.ToString();
                        env["PLAYNITE_GAME_NAME"] = game.Name ?? string.Empty;
                        env["PLAYNITE_GAME_INSTALL_DIR"] = game.InstallDirectory ?? string.Empty;
                        env["PLAYNITE_GAME_GAME_ID"] = game.GameId ?? string.Empty;
                        env["PLAYNITE_GAME_PLUGIN_ID"] = game.PluginId.ToString();
                        env["PLAYNITE_GAME_SOURCE"] = game.Source?.Name ?? string.Empty;
                        env["PLAYNITE_GAME_PLATFORMS"] = string.Join(";", game.Platforms?.Select(a => a.Name) ?? Enumerable.Empty<string>());
                        break;
                    case Emulator emulator:
                        env["PLAYNITE_EMULATOR_NAME"] = emulator.Name ?? string.Empty;
                        env["PLAYNITE_EMULATOR_INSTALL_DIR"] = emulator.InstallDir ?? string.Empty;
                        break;
                    case string or bool or int or long or double or Guid or Enum:
                        env["PLAYNITE_" + ToUpperSnake(pair.Key)] = Convert.ToString(pair.Value, System.Globalization.CultureInfo.InvariantCulture);
                        break;
                    default:
                        // PlayniteApi, CancelToken, args objects: no shell representation.
                        break;
                }
            }

            return env;
        }

        private static string ToUpperSnake(string name)
        {
            return Regex.Replace(name, "(?<=[a-z0-9])([A-Z])", "_$1").ToUpperInvariant();
        }

        public void Dispose()
        {
            if (!IsDisposed)
            {
                Kill();
                IsDisposed = true;
            }
        }
    }
}
