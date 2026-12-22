using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace SourceGit.ViewModels
{
    public enum MergeTestingState
    {
        Disabled = 0,
        Testing,
        WillCauseConflicts,
        UnknownError,
        NoConflicts,
    }

    public class Merge : Popup
    {
        public object Source
        {
            get;
        }

        public string Into
        {
            get;
        }

        public bool NeedCheckout
        {
            get => _target != null && !_target.FullName.Equals(_repo.CurrentBranch?.FullName, StringComparison.Ordinal);
        }

        public Models.MergeMode Mode
        {
            get => _mode;
            set
            {
                if (SetProperty(ref _mode, value))
                    CanEditMessage = _mode == Models.MergeMode.Default || _mode == Models.MergeMode.NoFastForward;
            }
        }

        public bool CanEditMessage
        {
            get => _canEditMessage;
            set => SetProperty(ref _canEditMessage, value);
        }

        public bool Edit
        {
            get;
            set;
        } = false;

        public MergeTestingState TestingState
        {
            get => _testingState;
            private set => SetProperty(ref _testingState, value);
        }

        public bool CanAutoStash
        {
            get => _repo.LocalChangesCount > 0 && Native.OS.GitVersion >= Models.GitVersions.MERGE_AUTOSTASH;
        }

        public bool AutoStash
        {
            get;
            set;
        } = Preferences.Instance.UseStashAndReapplyByDefault;

        public Merge(Repository repo, Models.Branch source, string into, bool forceFastForward)
        {
            _repo = repo;
            _sourceName = source.FriendlyName;

            _rememberMode = !forceFastForward;

            Source = source;
            Into = into;
            Mode = forceFastForward ? Models.MergeMode.FastForward : AutoSelectMergeMode();
            _initialMode = Mode;

            if (!forceFastForward)
                Test();
        }

        public Merge(Repository repo, Models.Branch source, Models.Branch into)
            : this(repo, source, into.Name, false)
        {
            _target = into;
        }

        public Merge(Repository repo, Models.Commit source, string into)
        {
            _repo = repo;
            _sourceName = source.SHA;

            Source = source;
            Into = into;
            Mode = AutoSelectMergeMode();
            _initialMode = Mode;

            Test();
        }

        public Merge(Repository repo, Models.Tag source, string into)
        {
            _repo = repo;
            _sourceName = source.Name;

            Source = source;
            Into = into;
            Mode = AutoSelectMergeMode();
            _initialMode = Mode;

            Test();
        }

        public override async Task<bool> Sure()
        {
            using var lockWatcher = _repo.LockWatcher();
            RememberMergeMode();
            ProgressDescription = $"Merging '{_sourceName}' into '{Into}' ...";

            var log = _repo.CreateLog($"Merging '{_sourceName}' into '{Into}'");
            Use(log);

            // With `--autostash` git itself takes care of the local changes: it reapplies them when the merge ends (right
            // away, or on commit / `merge --abort` after conflicts) and keeps them in the stash list when it cannot.
            var autoStash = AutoStash && CanAutoStash;
            var stashBefore = autoStash ? await new Commands.QueryRevisionByRefName(_repo.FullPath, "refs/stash").GetResultAsync() : null;

            var needCheckout = NeedCheckout;
            if (needCheckout && !await CheckoutTargetAsync(log, autoStash, stashBefore))
            {
                log.Complete();
                _repo.MarkBranchesDirtyManually();

                // Keep this popup to try again, unless the target has been checked out and only the local changes are in the way.
                return !NeedCheckout;
            }

            _repo.ClearCommitMessage();

            var succ = await new Commands.Merge(_repo.FullPath, _sourceName, Mode.Arg, _canEditMessage && Edit, autoStash)
                .Use(log)
                .ExecAsync();

            if (autoStash)
                await NotifyIfAutoStashKeptAsync(_repo, stashBefore);

            if (succ)
            {
                var squashMsgFile = Path.Combine(_repo.GitDir, "SQUASH_MSG");
                if (Mode == Models.MergeMode.Squash && File.Exists(squashMsgFile))
                {
                    var msg = await File.ReadAllTextAsync(squashMsgFile);
                    _repo.SetCommitMessage(msg);
                }

                await _repo.AutoUpdateSubmodulesAsync(log);
            }

            log.Complete();

            if (succ && _repo.SelectedViewIndex == 0)
            {
                var head = await new Commands.QueryRevisionByRefName(_repo.FullPath, "HEAD").GetResultAsync();
                _repo.NavigateToCommit(head, true);
            }

            // The refresh started by the checkout may have read the state before the merge.
            if (needCheckout)
                _repo.MarkBranchesDirtyManually();

            return true;
        }

        // Reapplying the auto-stashed changes may conflict with the merge result. Git then leaves them in the stash list
        // as 'autostash' but still exits with 0, so the only trace is a new stash entry.
        public static async Task NotifyIfAutoStashKeptAsync(Repository repo, string stashBefore)
        {
            var stashAfter = await new Commands.QueryRevisionByRefName(repo.FullPath, "refs/stash").GetResultAsync();
            if (!string.IsNullOrEmpty(stashAfter) && !stashAfter.Equals(stashBefore, StringComparison.Ordinal))
                repo.SendNotification(App.Text("Merge.AutoStashKept"));
        }

        // Git only merges into HEAD, so the target has to be checked out first when it is not the current branch.
        private async Task<bool> CheckoutTargetAsync(CommandLog log, bool autoStash, string stashBefore)
        {
            if (_repo.CurrentBranch is { IsDetachedHead: true } head)
            {
                var refs = await new Commands.QueryRefsContainsCommit(_repo.FullPath, head.Head).GetResultAsync();
                if (refs.Count == 0 && !await App.AskConfirmAsync(App.Text("Checkout.WarnLostCommits")))
                    return false;
            }

            var needPopStash = false;
            if (autoStash)
            {
                var stashed = await new Commands.Stash(_repo.FullPath)
                    .Use(log)
                    .PushAsync("autostash", false);
                if (!stashed)
                    return false;

                // Nothing is stashed when there are only untracked files. Do not pop a stash created by the user then.
                var stashAfter = await new Commands.QueryRevisionByRefName(_repo.FullPath, "refs/stash").GetResultAsync();
                needPopStash = !string.IsNullOrEmpty(stashAfter) && !stashAfter.Equals(stashBefore, StringComparison.Ordinal);
            }

            var succ = await new Commands.Checkout(_repo.FullPath)
                .Use(log)
                .BranchAsync(_target.Name, false);

            if (succ)
            {
                await _repo.AutoUpdateSubmodulesAsync(log);
                _repo.RefreshAfterCheckoutBranch(_target);
            }

            // Bring the local changes back even if the checkout failed. From here `git merge --autostash` takes care of them.
            if (needPopStash)
            {
                var popped = await new Commands.Stash(_repo.FullPath)
                    .Use(log)
                    .PopAsync("stash@{0}");
                if (!popped)
                {
                    await NotifyIfAutoStashKeptAsync(_repo, stashBefore);
                    return false;
                }
            }

            return succ;
        }

        private Models.MergeMode AutoSelectMergeMode()
        {
            var config = new Commands.Config(_repo.FullPath).Get($"branch.{Into}.mergeoptions");
            var mode = config switch
            {
                "--ff-only" => Models.MergeMode.FastForward,
                "--no-ff" => Models.MergeMode.NoFastForward,
                "--squash" => Models.MergeMode.Squash,
                "--no-commit" or "--no-ff --no-commit" => Models.MergeMode.DontCommit,
                _ => null,
            };

            if (mode != null)
                return mode;

            var preferredMergeModeIdx = _repo.Settings.PreferredMergeMode;
            if (preferredMergeModeIdx < 0 || preferredMergeModeIdx >= Models.MergeMode.Supported.Length)
                return Models.MergeMode.Default;

            return Models.MergeMode.Supported[preferredMergeModeIdx];
        }

        // The last mode picked by hand becomes the repository's preferred merge mode, so the next merge starts
        // from it. A mode that only came from `branch.<name>.mergeoptions` and was left as is, or the forced
        // fast-forward of "Fast-Forward to ...", is not a choice and must not overwrite the preference.
        private void RememberMergeMode()
        {
            if (!_rememberMode || Mode == _initialMode)
                return;

            var idx = Array.IndexOf(Models.MergeMode.Supported, Mode);
            if (idx < 0 || _repo.Settings.PreferredMergeMode == idx)
                return;

            _repo.Settings.PreferredMergeMode = idx;
            _repo.Settings.Save();
        }

        private void Test()
        {
            if (Native.OS.GitVersion < Models.GitVersions.TESTING_MERGE)
                return;

            TestingState = MergeTestingState.Testing;

            Task.Run(async () =>
            {
                var exitCode = await new Commands.MergeTree(_repo.FullPath, _sourceName, Into)
                    .GetExitCodeAsync()
                    .ConfigureAwait(false);

                Dispatcher.UIThread.Post(() => TestingState = exitCode switch
                {
                    0 => MergeTestingState.NoConflicts,
                    1 => MergeTestingState.WillCauseConflicts,
                    _ => MergeTestingState.UnknownError,
                });
            });
        }

        private readonly Repository _repo = null;
        private readonly string _sourceName;
        private readonly Models.Branch _target = null;
        private Models.MergeMode _mode = Models.MergeMode.Default;
        private Models.MergeMode _initialMode = null;
        private bool _rememberMode = true;
        private bool _canEditMessage = true;
        private MergeTestingState _testingState = MergeTestingState.Disabled;
    }
}
