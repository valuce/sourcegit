using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.ViewModels
{
    /// <summary>
    ///     A change of a commit shown in the information page of the commit detail, which can be expanded
    ///     in place to show its diff. The diff is only loaded the first time the change is expanded.
    /// </summary>
    public class ExpandableChange : ObservableObject
    {
        public Models.Change Change
        {
            get;
        }

        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (!SetProperty(ref _isExpanded, value) || !value)
                    return;

                if (_diff == null)
                    Diff = new DiffContext(_repo, new Models.DiffOption(_commit, Change));
                else
                    _diff.CheckSettings();
            }
        }

        public DiffContext Diff
        {
            get => _diff;
            private set => SetProperty(ref _diff, value);
        }

        public ExpandableChange(string repo, Models.Commit commit, Models.Change change)
        {
            _repo = repo;
            _commit = commit;
            Change = change;
        }

        private readonly string _repo;
        private readonly Models.Commit _commit;
        private bool _isExpanded = false;
        private DiffContext _diff = null;
    }
}
