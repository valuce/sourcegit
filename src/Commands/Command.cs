using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    public partial class Command
    {
        public class Result
        {
            public bool IsSuccess { get; set; } = false;
            public string StdOut { get; set; } = string.Empty;
            public string StdErr { get; set; } = string.Empty;

            public static Result Failed(string reason) => new Result() { StdErr = reason };
        }

        public enum EditorType
        {
            None,
            CoreEditor,
            RebaseEditor,
        }

        public string Context { get; set; } = string.Empty;
        public string WorkingDirectory { get; set; } = null;
        public EditorType Editor { get; set; } = EditorType.CoreEditor;
        public string SSHKey { get; set; } = string.Empty;
        public string Args { get; set; } = string.Empty;

        // Only used in `ExecAsync` mode.
        public CancellationToken CancellationToken { get; set; } = CancellationToken.None;
        public bool RaiseError { get; set; } = true;
        public Models.ICommandLog Log { get; set; } = null;

        /// <summary>
        ///     Commands that run in an opened repository, or in a folder inside it (a submodule), use the SSH key in its
        ///     settings when they are not given another one (the key of a remote). It is passed with `GIT_SSH_COMMAND`,
        ///     which the git processes of the submodules and git-lfs inherit, unlike the config of the repository.
        /// </summary>
        public static void RegisterRepository(string path, Models.RepositorySettings settings)
        {
            lock (s_repositories)
                s_repositories[NormalizePath(path)] = settings;
        }

        public static void UnregisterRepository(string path)
        {
            lock (s_repositories)
                s_repositories.Remove(NormalizePath(path));
        }

        /// <summary>
        ///     Finds the SSH key of the innermost opened repository that has one and contains the given folder.
        /// </summary>
        public static string FindRepositorySSHKey(string dir)
        {
            if (string.IsNullOrEmpty(dir))
                return null;

            lock (s_repositories)
            {
                if (s_repositories.Count == 0)
                    return null;

                var path = NormalizePath(dir);
                var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                string found = null;
                var foundLength = -1;

                foreach (var (repo, settings) in s_repositories)
                {
                    var key = settings.SSHKey;
                    if (string.IsNullOrEmpty(key) || repo.Length <= foundLength)
                        continue;

                    var isInside = path.Length == repo.Length
                        ? path.Equals(repo, comparison)
                        : path.Length > repo.Length && path[repo.Length] == '/' && path.StartsWith(repo, comparison);

                    if (isInside)
                    {
                        found = key;
                        foundLength = repo.Length;
                    }
                }

                return found;
            }
        }

        public static string BuildSSHCommand(string sshKey)
        {
            return $"ssh -i '{sshKey}' -o AddKeysToAgent=yes";
        }

        public async Task<bool> ExecAsync()
        {
            Log?.AppendLine($"$ git {Args}\n");

            var errs = new List<string>();

            using var proc = new Process();
            proc.StartInfo = CreateGitStartInfo(true);
            proc.OutputDataReceived += (_, e) => HandleOutput(e.Data, errs);
            proc.ErrorDataReceived += (_, e) => HandleOutput(e.Data, errs);

            // Git LFS only reports progress to a terminal by default, but it is shown in the popup of the running command.
            if (Log != null)
                proc.StartInfo.Environment["GIT_LFS_FORCE_PROGRESS"] = "1";

            var captured = new CapturedProcess() { Process = proc };
            var capturedLock = new object();
            try
            {
                proc.Start();

                // Not safe, please only use `CancellationToken` in readonly commands.
                if (CancellationToken.CanBeCanceled)
                {
                    CancellationToken.Register(() =>
                    {
                        lock (capturedLock)
                        {
                            try
                            {
                                if (captured is { Process: { HasExited: false } })
                                    Native.OS.TerminateProcess(captured.Process);
                            }
                            catch
                            {
                                // Ignore errors when trying to terminate the process.
                            }
                        }
                    });
                }
            }
            catch (Exception e)
            {
                if (RaiseError)
                    RaiseException(e.Message);

                Log?.AppendLine(string.Empty);
                return false;
            }

            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            try
            {
                await proc.WaitForExitAsync(CancellationToken).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                HandleOutput(e.Message, errs);
            }

            lock (capturedLock)
            {
                captured.Process = null;
            }

            Log?.AppendLine(string.Empty);

            if (!CancellationToken.IsCancellationRequested && proc.ExitCode != 0)
            {
                if (RaiseError)
                {
                    var errMsg = string.Join("\n", errs).Trim();
                    if (!string.IsNullOrEmpty(errMsg))
                        RaiseException(errMsg);
                }

                return false;
            }

            return true;
        }

        protected Result ReadToEnd()
        {
            using var proc = new Process();
            proc.StartInfo = CreateGitStartInfo(true);

            try
            {
                proc.Start();
            }
            catch (Exception e)
            {
                return Result.Failed(e.Message);
            }

            var rs = new Result() { IsSuccess = true };
            rs.StdOut = proc.StandardOutput.ReadToEnd();
            rs.StdErr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();

            rs.IsSuccess = proc.ExitCode == 0;
            return rs;
        }

        protected async Task<Result> ReadToEndAsync()
        {
            using var proc = new Process();
            proc.StartInfo = CreateGitStartInfo(true);

            try
            {
                proc.Start();
            }
            catch (Exception e)
            {
                return Result.Failed(e.Message);
            }

            var stdOutTask = proc.StandardOutput.ReadToEndAsync(CancellationToken);
            var stdErrTask = proc.StandardError.ReadToEndAsync(CancellationToken);
            var waitForExitTask = proc.WaitForExitAsync(CancellationToken);

            await Task.WhenAll(stdOutTask, stdErrTask, waitForExitTask).ConfigureAwait(false);

            return new Result
            {
                IsSuccess = proc.ExitCode == 0,
                StdOut = await stdOutTask.ConfigureAwait(false),
                StdErr = await stdErrTask.ConfigureAwait(false)
            };
        }

        protected ProcessStartInfo CreateGitStartInfo(bool redirect)
        {
            var useSetSid = CancellationToken.CanBeCanceled && Native.OS.SupportSetSid();
            var selfExecFile = Environment.ProcessPath;
            var builder = new StringBuilder(2048);

            if (useSetSid)
                builder.Append(Native.OS.GitExecutable.Quoted()).Append(' ');

            builder
                .Append("--no-pager -c core.quotepath=off -c credential.helper=")
                .Append(Native.OS.CredentialHelper)
                .Append(' ');

            switch (Editor)
            {
                case EditorType.CoreEditor:
                    builder.Append($"""-c core.editor="\"{selfExecFile}\" --core-editor" """);
                    break;
                case EditorType.RebaseEditor:
                    builder.Append($"""-c core.editor="\"{selfExecFile}\" --rebase-message-editor" -c sequence.editor="\"{selfExecFile}\" --rebase-todo-editor" -c rebase.abbreviateCommands=true """);
                    break;
                default:
                    builder.Append("-c core.editor=true ");
                    break;
            }

            builder.Append(Args);

            var start = new ProcessStartInfo();
            start.FileName = useSetSid ? Native.OS.GetSetSidExecutable() : Native.OS.GitExecutable;
            start.Arguments = builder.ToString();
            start.UseShellExecute = false;
            start.CreateNoWindow = true;

            if (redirect)
            {
                start.RedirectStandardOutput = true;
                start.RedirectStandardError = true;
                start.StandardOutputEncoding = Encoding.UTF8;
                start.StandardErrorEncoding = Encoding.UTF8;
            }

            // Force using this app as SSH askpass program
            start.Environment.Add("SSH_ASKPASS", selfExecFile); // Can not use parameter here, because it invoked by SSH with `exec`
            start.Environment.Add("SSH_ASKPASS_REQUIRE", "prefer");
            start.Environment.Add("SOURCEGIT_LAUNCH_AS_ASKPASS", "TRUE");
            if (!OperatingSystem.IsLinux())
                start.Environment.Add("DISPLAY", "required");

            // If an SSH private key was provided (or the repository has one), sets the environment.
            if (!start.Environment.ContainsKey("GIT_SSH_COMMAND"))
            {
                var sshKey = string.IsNullOrEmpty(SSHKey) ? FindRepositorySSHKey(WorkingDirectory) : SSHKey;
                if (!string.IsNullOrEmpty(sshKey))
                    start.Environment.Add("GIT_SSH_COMMAND", BuildSSHCommand(sshKey));
            }

            // Force the C locale on Unix, so that git's output (including fatal errors) can always be parsed.
            if (!OperatingSystem.IsWindows())
            {
                start.Environment.Add("LANG", "C");
                start.Environment.Add("LC_ALL", "C");
            }

            // Working directory
            if (!string.IsNullOrEmpty(WorkingDirectory))
                start.WorkingDirectory = WorkingDirectory;

            return start;
        }

        protected void RaiseException(string error)
        {
            Models.Notification.Send(Context, error, true);
        }

        private void HandleOutput(string line, List<string> errs)
        {
            if (line == null)
                return;

            Log?.AppendLine(line);

            // Lines to hide in error message.
            if (line.Length > 0)
            {
                if (line.StartsWith("remote: Enumerating objects:", StringComparison.Ordinal) ||
                    line.StartsWith("remote: Counting objects:", StringComparison.Ordinal) ||
                    line.StartsWith("remote: Compressing objects:", StringComparison.Ordinal) ||
                    line.StartsWith("Filtering content:", StringComparison.Ordinal) ||
                    line.StartsWith("hint:", StringComparison.Ordinal))
                    return;

                if (REG_PROGRESS().IsMatch(line))
                    return;
            }

            errs.Add(line);
        }

        private static string NormalizePath(string path)
        {
            try
            {
                path = Path.GetFullPath(path);
            }
            catch
            {
                // Keep it as it is.
            }

            return path.Replace('\\', '/').TrimEnd('/');
        }

        private class CapturedProcess
        {
            public Process Process { get; set; } = null;
        }

        private static readonly Dictionary<string, Models.RepositorySettings> s_repositories = new();

        [GeneratedRegex(@"\d+%")]
        private static partial Regex REG_PROGRESS();
    }
}
