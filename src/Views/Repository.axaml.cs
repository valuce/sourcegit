using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace SourceGit.Views
{
    public partial class Repository : UserControl
    {
        public static readonly DirectProperty<Repository, bool> IsCommitSearchPanelVisibleProperty =
            AvaloniaProperty.RegisterDirect<Repository, bool>(
                nameof(IsCommitSearchPanelVisible),
                static o => o.IsCommitSearchPanelVisible,
                static (o, v) => o.IsCommitSearchPanelVisible = v);

        public bool IsCommitSearchPanelVisible
        {
            get => _isCommitSearchPanelVisible;
            set
            {
                if (SetAndRaise(IsCommitSearchPanelVisibleProperty, ref _isCommitSearchPanelVisible, value))
                    CalculateSidebarWidth();
            }
        }

        public static readonly DirectProperty<Repository, bool> IsNormalSidebarVisibleProperty =
            AvaloniaProperty.RegisterDirect<Repository, bool>(
                nameof(IsNormalSidebarVisible),
                static o => o.IsNormalSidebarVisible,
                static (o, v) => o.IsNormalSidebarVisible = v);

        public bool IsNormalSidebarVisible
        {
            get => _isNormalSidebarVisible;
            set
            {
                if (SetAndRaise(IsNormalSidebarVisibleProperty, ref _isNormalSidebarVisible, value))
                {
                    CalculateSidebarWidth();
                    if (value)
                        UpdateLeftSidebarLayout();
                }
            }
        }

        public static readonly DirectProperty<Repository, double> SidebarMinWidthProperty =
            AvaloniaProperty.RegisterDirect<Repository, double>(
                nameof(SidebarMinWidth),
                static o => o.SidebarMinWidth,
                static (o, v) => o.SidebarMinWidth = v);

        public double SidebarMinWidth
        {
            get => _sidebarMinWidth;
            set => SetAndRaise(SidebarMinWidthProperty, ref _sidebarMinWidth, value);
        }

        public static readonly DirectProperty<Repository, GridLength> SidebarWidthProperty =
            AvaloniaProperty.RegisterDirect<Repository, GridLength>(
                nameof(SidebarWidth),
                static o => o.SidebarWidth,
                static (o, v) => o.SidebarWidth = v);

        public GridLength SidebarWidth
        {
            get => _sidebarWidth;
            set
            {
                if (SetAndRaise(SidebarWidthProperty, ref _sidebarWidth, value))
                {
                    var layout = ViewModels.Preferences.Instance.Layout;
                    if (_isCommitSearchPanelVisible)
                        layout.RepositorySearchCommitWidth = value.Value;
                    else if (_isNormalSidebarVisible)
                        layout.RepositorySidebarWidth = value.Value;
                }
            }
        }

        public Repository()
        {
            _sidebarWidth = new GridLength(ViewModels.Preferences.Instance.Layout.RepositorySidebarWidth);
            InitializeComponent();

            // The branch trees handle this event when the pointer is over their rows.
            LeftSidebarScroller.AddHandler(DragDrop.DragOverEvent, OnLeftSidebarDragOver, RoutingStrategies.Bubble, true);

            _defaultLeftSidebarGroups =
            [
                ("PinnedBranches", PinnedBranchGroupHeader, PinnedBranchTree),
                ("LocalBranches", LocalBranchGroupHeader, LocalBranchTree),
                ("Remotes", RemoteGroupHeader, RemoteBranchTree),
                ("Tags", TagGroupHeader, TagsList),
                ("Submodules", SubmoduleGroupHeader, SubmoduleList),
                ("Worktrees", WorktreeGroupHeader, WorktreeList),
            ];
            _leftSidebarGroups = [.. _defaultLeftSidebarGroups];

            foreach (var (_, header, _) in _defaultLeftSidebarGroups)
            {
                header.AddHandler(PointerPressedEvent, OnLeftSidebarGroupHeaderPointerPressed, RoutingStrategies.Tunnel);
                header.AddHandler(PointerMovedEvent, OnLeftSidebarGroupHeaderPointerMoved, RoutingStrategies.Tunnel, true);
                header.AddHandler(PointerReleasedEvent, OnLeftSidebarGroupHeaderPointerReleased, RoutingStrategies.Tunnel);
                header.PointerCaptureLost += OnLeftSidebarGroupHeaderPointerCaptureLost;
                header.ContextRequested += OnLeftSidebarGroupHeaderContextRequested;
            }

            ApplyLeftSidebarGroupOrder();

            LeftSidebarGroups.AddHandler(RequestBringIntoViewEvent, OnLeftSidebarRequestBringIntoView);
            LeftSidebarGroups.AddHandler(KeyDownEvent, OnLeftSidebarKeyDown, RoutingStrategies.Tunnel);
            FilterBox.AddHandler(KeyDownEvent, OnLeftSidebarFilterKeyDown, RoutingStrategies.Tunnel);
        }

        protected override void OnLoaded(RoutedEventArgs e)
        {
            base.OnLoaded(e);

            // The order of the groups is shared by all repositories: follow it when it is changed in another tab.
            var layout = ViewModels.Preferences.Instance.Layout;
            layout.PropertyChanged -= OnLayoutPropertyChanged;
            layout.PropertyChanged += OnLayoutPropertyChanged;

            ApplyLeftSidebarGroupOrder();
            UpdateLeftSidebarLayout();
        }

        protected override void OnUnloaded(RoutedEventArgs e)
        {
            ViewModels.Preferences.Instance.Layout.PropertyChanged -= OnLayoutPropertyChanged;
            CancelLeftSidebarGroupDrag();
            base.OnUnloaded(e);
        }

        private void OnLayoutPropertyChanged(object _, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ViewModels.LayoutInfo.RepositorySidebarGroupOrder))
                ApplyLeftSidebarGroupOrder();
        }

        private void OnDragOverPatchFile(object _, DragEventArgs e)
        {
            e.DragEffects = GetDroppedPatchFile(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void OnDropPatchFile(object _, DragEventArgs e)
        {
            var file = GetDroppedPatchFile(e);
            if (file == null)
                return;

            e.Handled = true;
            if (DataContext is ViewModels.Repository repo)
                repo.ApplyPatchFile(file);
        }

        private string GetDroppedPatchFile(DragEventArgs e)
        {
            if (DataContext is not ViewModels.Repository { IsBare: false } repo || !repo.CanCreatePopup())
                return null;

            if (!e.DataTransfer.Contains(DataFormat.File))
                return null;

            var files = e.DataTransfer.TryGetFiles();
            if (files is not { Length: 1 })
                return null;

            var file = files[0].Path.LocalPath;
            return ViewModels.Apply.IsPatchFile(file) && File.Exists(file) ? file : null;
        }

        private async void OnOpenConfigure(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
            {
                await this.ShowDialogAsync(new ViewModels.RepositoryConfigure(repo));
                e.Handled = true;
            }
        }

        private async void OnSkipInProgress(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
                await repo.SkipMergeAsync();

            e.Handled = true;
        }

        private void OnResolveInProgress(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
                repo.SelectedViewIndex = 1;

            e.Handled = true;
        }

        private async void OnAbortInProgress(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
                await repo.AbortMergeAsync();

            e.Handled = true;
        }

        private void OnShowSidebarDashboard(object _, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
                repo.Histories.IsSearchingCommits = false;

            e.Handled = true;
        }

        private void OnShowSidebarCommitSearch(object _, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
                repo.Histories.IsSearchingCommits = true;

            e.Handled = true;
        }

        private void OnOpenAdvancedHistoriesOptions(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && DataContext is ViewModels.Repository repo)
                Histories.OpenAdvancedOptionsMenu(button, repo.Histories);

            e.Handled = true;
        }

        private void OnToggleSidebarFilter(object _, RoutedEventArgs e)
        {
            FilterBox.Focus();
            e.Handled = true;
        }

        private void OnPinnedBranchTreeSelectionChanged(object _1, RoutedEventArgs _2)
        {
            LocalBranchTree.UnselectAll();
            RemoteBranchTree.UnselectAll();
            TagsList.UnselectAll();
        }

        private void OnLocalBranchTreeSelectionChanged(object _1, RoutedEventArgs _2)
        {
            PinnedBranchTree.UnselectAll();
            RemoteBranchTree.UnselectAll();
            TagsList.UnselectAll();
        }

        private void OnRemoteBranchTreeSelectionChanged(object _1, RoutedEventArgs _2)
        {
            PinnedBranchTree.UnselectAll();
            LocalBranchTree.UnselectAll();
            TagsList.UnselectAll();
        }

        private void OnTagsSelectionChanged(object _1, RoutedEventArgs _2)
        {
            PinnedBranchTree.UnselectAll();
            LocalBranchTree.UnselectAll();
            RemoteBranchTree.UnselectAll();
        }

        private void OnWorktreeContextRequested(object sender, ContextRequestedEventArgs e)
        {
            if (sender is Control { DataContext: ViewModels.Worktree worktree } ctrl && DataContext is ViewModels.Repository repo)
            {
                var menu = new ContextMenu();

                var switchTo = new MenuItem();
                switchTo.Header = App.Text("Worktree.Open");
                switchTo.Icon = this.CreateMenuIcon("Icons.Folder.Open");
                switchTo.Click += (_, ev) =>
                {
                    repo.OpenWorktree(worktree);
                    ev.Handled = true;
                };
                menu.Items.Add(switchTo);
                menu.Items.Add(new MenuItem() { Header = "-" });

                if (worktree.IsLocked)
                {
                    var unlock = new MenuItem();
                    unlock.Header = App.Text("Worktree.Unlock");
                    unlock.Icon = this.CreateMenuIcon("Icons.Unlock");
                    unlock.Click += async (_, ev) =>
                    {
                        await repo.UnlockWorktreeAsync(worktree);
                        ev.Handled = true;
                    };
                    menu.Items.Add(unlock);
                }
                else
                {
                    var loc = new MenuItem();
                    loc.Header = App.Text("Worktree.Lock");
                    loc.Icon = this.CreateMenuIcon("Icons.Lock");
                    loc.IsEnabled = !worktree.IsMain;
                    loc.Click += async (_, ev) =>
                    {
                        await repo.LockWorktreeAsync(worktree);
                        ev.Handled = true;
                    };
                    menu.Items.Add(loc);
                }

                var remove = new MenuItem();
                remove.Header = App.Text("Worktree.Remove");
                remove.Icon = this.CreateMenuIcon("Icons.Clear");
                remove.IsEnabled = !worktree.IsCurrent && !worktree.IsMain;
                remove.Click += (_, ev) =>
                {
                    if (repo.CanCreatePopup())
                        repo.ShowPopup(new ViewModels.RemoveWorktree(repo, worktree));
                    ev.Handled = true;
                };
                menu.Items.Add(remove);

                var copy = new MenuItem();
                copy.Header = App.Text("Worktree.CopyPath");
                copy.Icon = this.CreateMenuIcon("Icons.Copy");
                copy.Click += async (_, ev) =>
                {
                    await this.CopyTextAsync(worktree.FullPath);
                    ev.Handled = true;
                };
                menu.Items.Add(new MenuItem() { Header = "-" });
                menu.Items.Add(copy);
                menu.Open(ctrl);
            }

            e.Handled = true;
        }

        private void OnWorktreeDoubleTapped(object sender, TappedEventArgs e)
        {
            if (sender is Control { DataContext: ViewModels.Worktree worktree } && DataContext is ViewModels.Repository repo)
                repo.OpenWorktree(worktree);

            e.Handled = true;
        }

        private void OnWorktreeListPropertyChanged(object _, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == ItemsControl.ItemsSourceProperty || e.Property == IsVisibleProperty)
                UpdateLeftSidebarLayout();
        }

        private void OnLeftSidebarRowsChanged(object _, RoutedEventArgs e)
        {
            UpdateLeftSidebarLayout();
            e.Handled = true;
        }

        private void UpdateLeftSidebarLayout()
        {
            if (DataContext is not ViewModels.Repository vm)
                return;

            // All groups share the same scroll viewer, so every list is simply as tall as all of its rows.
            PinnedBranchTree.Height = PinnedBranchTree.Rows.Count * 24.0;
            LocalBranchTree.Height = LocalBranchTree.Rows.Count * 24.0;
            RemoteBranchTree.Height = RemoteBranchTree.Rows.Count * 24.0;
            TagsList.Height = TagsList.Rows * 24.0;
            SubmoduleList.Height = SubmoduleList.Rows * 24.0;
            WorktreeList.Height = vm.Worktrees.Count * 24.0;
        }

        private void OnLeftSidebarLayoutUpdated(object _1, EventArgs _2)
        {
            // Pin the header of the group at the top of the viewport, until the next group's header pushes it away.
            // NOTE: use the real (pixel-snapped) position of the scrolled content rather than the raw scroll offset,
            //       otherwise pinned headers can be off by a fraction of a pixel and let the rows below show through.
            var offset = -LeftSidebarGroups.Bounds.Top;
            foreach (var (_, header, content) in _leftSidebarGroups)
            {
                var top = header.Bounds.Top;
                var end = content.IsVisible ? content.Bounds.Bottom : header.Bounds.Bottom;
                var shift = Math.Clamp(offset - top, 0, Math.Max(0, end - header.Bounds.Bottom));

                if (header.RenderTransform is TranslateTransform translate)
                    translate.Y = shift;
                else
                    header.RenderTransform = new TranslateTransform(0, shift);

                header.Classes.Set("stuck", shift > 0);
            }
        }

        private void OnLeftSidebarGroupHeaderClick(object sender, RoutedEventArgs e)
        {
            // Collapsing a pinned group: keep its header where it was clicked and let the next group follow right after it.
            if (sender is ToggleButton { IsChecked: false } header && e.Source == header && header.Classes.Contains("stuck"))
                LeftSidebarScroller.Offset = new Vector(0, header.Bounds.Top);
        }

        private void OnLeftSidebarRequestBringIntoView(object _, RequestBringIntoViewEventArgs e)
        {
            // Rows brought into view (keyboard navigation, locating a branch...) must not end up behind a pinned group header.
            if (e.TargetObject is Visual target && target.FindAncestorOfType<ListBoxItem>(true) != null)
            {
                var rect = e.TargetRect;
                e.TargetRect = new Rect(rect.X, rect.Y - 28.0, rect.Width, rect.Height + 28.0);
            }
        }

        private void OnLeftSidebarKeyDown(object _, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && _isDraggingLeftSidebarGroup)
            {
                CancelLeftSidebarGroupDrag();
                e.Handled = true;
                return;
            }

            if (e.KeyModifiers != KeyModifiers.None)
                return;

            if (e.Key is Key.PageUp or Key.PageDown)
            {
                // The lists inside can not scroll by themselves anymore, so page the whole sidebar instead.
                var page = Math.Max(24.0, LeftSidebarScroller.Viewport.Height - 28.0);
                var offset = LeftSidebarScroller.Offset;
                LeftSidebarScroller.Offset = offset.WithY(e.Key == Key.PageUp ? offset.Y - page : offset.Y + page);
                e.Handled = true;
                return;
            }

            if (e.Key is not (Key.Up or Key.Down or Key.Left or Key.Right))
                return;

            // Arrow keys walk through the whole sidebar as one tree: the group headers and the rows of the expanded groups.
            var group = Array.FindIndex(_leftSidebarGroups, g => g.Header == e.Source);
            if (group >= 0)
                e.Handled = OnLeftSidebarHeaderKeyDown(group, e.Key);
            else if (e.Source is Visual source && source.FindAncestorOfType<ListBoxItem>(true) is { } item)
                e.Handled = OnLeftSidebarRowKeyDown(item, e.Key);
        }

        private void OnLeftSidebarFilterKeyDown(object _, KeyEventArgs e)
        {
            if (e.Key == Key.Down && e.KeyModifiers == KeyModifiers.None && FocusLeftSidebarHeader(0, 1))
                e.Handled = true;
        }

        private bool OnLeftSidebarHeaderKeyDown(int group, Key key)
        {
            var header = _leftSidebarGroups[group].Header;
            switch (key)
            {
                case Key.Up:
                    // Previous group: its last row if it is expanded, its header otherwise. Above the first group is the filter.
                    for (var i = group - 1; i >= 0; i--)
                    {
                        if (!_leftSidebarGroups[i].Header.IsVisible)
                            continue;

                        if (GetLeftSidebarGroupList(i) is { ItemCount: > 0 } prev)
                            FocusLeftSidebarRow(prev, prev.ItemCount - 1);
                        else
                            FocusLeftSidebarHeader(i, -1);

                        return true;
                    }

                    FilterBox.Focus(NavigationMethod.Directional);
                    return true;
                case Key.Down:
                    if (GetLeftSidebarGroupList(group) is { ItemCount: > 0 } list)
                        FocusLeftSidebarRow(list, 0);
                    else
                        FocusLeftSidebarHeader(group + 1, 1);
                    return true;
                case Key.Left:
                    if (header.IsChecked == true)
                    {
                        header.IsChecked = false;

                        // Same as collapsing a pinned group with the mouse: keep its header in place.
                        if (header.Classes.Contains("stuck"))
                            LeftSidebarScroller.Offset = new Vector(0, header.Bounds.Top);
                    }
                    return true;
                case Key.Right:
                    if (header.IsChecked != true)
                        header.IsChecked = true;
                    else if (GetLeftSidebarGroupList(group) is { ItemCount: > 0 } rows)
                        FocusLeftSidebarRow(rows, 0);
                    return true;
                default:
                    return false;
            }
        }

        private bool OnLeftSidebarRowKeyDown(ListBoxItem item, Key key)
        {
            var list = item.FindAncestorOfType<ListBox>();
            if (list == null)
                return false;

            var group = Array.FindIndex(_leftSidebarGroups, g => g.Content == list || g.Content.IsVisualAncestorOf(list));
            var index = list.IndexFromContainer(item);
            if (group < 0 || index < 0)
                return false;

            var content = _leftSidebarGroups[group].Content;
            var (depth, isFolder, isExpanded) = GetLeftSidebarRowInfo(item.DataContext);
            switch (key)
            {
                case Key.Up when index == 0:
                    FocusLeftSidebarHeader(group, 1);
                    return true;
                case Key.Down when index == list.ItemCount - 1:
                    FocusLeftSidebarHeader(group + 1, 1);
                    return true;
                case Key.Left:
                    if (isFolder && isExpanded)
                    {
                        ToggleLeftSidebarRow(content, item.DataContext);
                    }
                    else if (depth > 0)
                    {
                        for (var i = index - 1; i >= 0; i--)
                        {
                            if (GetLeftSidebarRowInfo(list.Items[i]).Depth < depth)
                            {
                                FocusLeftSidebarRow(list, i);
                                break;
                            }
                        }
                    }
                    else
                    {
                        FocusLeftSidebarHeader(group, 1);
                    }
                    return true;
                case Key.Right when isFolder:
                    if (!isExpanded)
                        ToggleLeftSidebarRow(content, item.DataContext);
                    else if (index + 1 < list.ItemCount)
                        FocusLeftSidebarRow(list, index + 1);
                    return true;
                default:
                    return false;
            }
        }

        private ListBox GetLeftSidebarGroupList(int group)
        {
            var content = _leftSidebarGroups[group].Content;
            if (!content.IsVisible)
                return null;

            return content as ListBox ?? content.FindDescendantOfType<ListBox>();
        }

        private bool FocusLeftSidebarHeader(int group, int step)
        {
            // Skip hidden groups in the direction of travel. Nothing to move to: stay where we are.
            while (group >= 0 && group < _leftSidebarGroups.Length && !_leftSidebarGroups[group].Header.IsVisible)
                group += step;

            if (group < 0 || group >= _leftSidebarGroups.Length)
                return false;

            // The header becomes the only selected item in the sidebar.
            for (var i = 0; i < _leftSidebarGroups.Length; i++)
                GetLeftSidebarGroupList(i)?.UnselectAll();

            var header = _leftSidebarGroups[group].Header;
            header.Focus(NavigationMethod.Directional);
            header.BringIntoView();
            return true;
        }

        private static void FocusLeftSidebarRow(ListBox list, int index)
        {
            list.SelectedIndex = index;
            list.ScrollIntoView(index);
            list.ContainerFromIndex(index)?.Focus(NavigationMethod.Directional);
        }

        private static (int Depth, bool IsFolder, bool IsExpanded) GetLeftSidebarRowInfo(object row)
        {
            return row switch
            {
                ViewModels.BranchTreeNode node => (node.Depth, !node.IsBranch, node.IsExpanded),
                ViewModels.TagTreeNode node => (node.Depth, node.IsFolder, node.IsExpanded),
                ViewModels.SubmoduleTreeNode node => (node.Depth, node.IsFolder, node.IsExpanded),
                _ => (0, false, false),
            };
        }

        private static void ToggleLeftSidebarRow(Control content, object row)
        {
            switch (row)
            {
                case ViewModels.BranchTreeNode node when content is BranchTree tree:
                    tree.ToggleNodeIsExpanded(node);
                    break;
                case ViewModels.TagTreeNode node when content is TagsView tags:
                    tags.ToggleNodeIsExpanded(node);
                    break;
                case ViewModels.SubmoduleTreeNode node when content is SubmodulesView submodules:
                    submodules.ToggleNodeIsExpanded(node);
                    break;
            }
        }

        private void OnLeftSidebarFilterTextChanged(object _1, TextChangedEventArgs _2)
        {
            LeftSidebarScroller.ScrollToHome();
        }

        private void ApplyLeftSidebarGroupOrder()
        {
            // The groups the user arranged come first, in that order. The others keep their default order after them.
            var saved = ViewModels.Preferences.Instance.Layout.RepositorySidebarGroupOrder;
            var ordered = new List<(string Id, ToggleButton Header, Control Content)>(_defaultLeftSidebarGroups.Length);
            if (saved != null)
            {
                foreach (var id in saved)
                {
                    var index = Array.FindIndex(_defaultLeftSidebarGroups, g => g.Id.Equals(id, StringComparison.Ordinal));
                    if (index >= 0 && !ordered.Contains(_defaultLeftSidebarGroups[index]))
                        ordered.Add(_defaultLeftSidebarGroups[index]);
                }
            }

            foreach (var group in _defaultLeftSidebarGroups)
            {
                if (!ordered.Contains(group))
                    ordered.Add(group);
            }

            for (var i = 0; i < ordered.Count; i++)
            {
                var group = ordered[i];
                _leftSidebarGroups[i] = group;
                Grid.SetRow(group.Header, i * 2);
                Grid.SetRow(group.Content, i * 2 + 1);
            }
        }

        private void MoveLeftSidebarGroup(int from, int before)
        {
            // Puts the group at `from` right before the group at `before`, or after all of them when `before` is their count.
            if (from < 0 || from >= _leftSidebarGroups.Length || before < 0 || before > _leftSidebarGroups.Length)
                return;

            var to = before > from ? before - 1 : before;
            if (to == from)
                return;

            var ids = new List<string>(_leftSidebarGroups.Length);
            foreach (var group in _leftSidebarGroups)
                ids.Add(group.Id);

            var (id, header, _) = _leftSidebarGroups[from];
            ids.RemoveAt(from);
            ids.Insert(to, id);

            ViewModels.Preferences.Instance.Layout.RepositorySidebarGroupOrder = ids;
            ApplyLeftSidebarGroupOrder();
            Dispatcher.UIThread.Post(() => header.BringIntoView(), DispatcherPriority.Background);
        }

        private bool IsLeftSidebarGroupOrderDefault()
        {
            for (var i = 0; i < _leftSidebarGroups.Length; i++)
            {
                if (_leftSidebarGroups[i].Header != _defaultLeftSidebarGroups[i].Header)
                    return false;
            }

            return true;
        }

        private int FindVisibleLeftSidebarGroup(int start, int step)
        {
            for (var i = start; i >= 0 && i < _leftSidebarGroups.Length; i += step)
            {
                if (_leftSidebarGroups[i].Header.IsVisible)
                    return i;
            }

            return -1;
        }

        private void OnLeftSidebarGroupHeaderContextRequested(object sender, ContextRequestedEventArgs e)
        {
            if (sender is not ToggleButton header)
                return;

            var index = Array.FindIndex(_leftSidebarGroups, g => g.Header == header);
            if (index < 0)
                return;

            // Hidden groups (no pinned branches...) are skipped: moving past them would change nothing on screen.
            var prev = FindVisibleLeftSidebarGroup(index - 1, -1);
            var next = FindVisibleLeftSidebarGroup(index + 1, 1);

            var moveToTop = new MenuItem();
            moveToTop.Header = App.Text("Repository.SidebarGroup.MoveToTop");
            moveToTop.Icon = this.CreateMenuIcon("Icons.Top");
            moveToTop.IsEnabled = prev >= 0;
            moveToTop.Click += (_, ev) =>
            {
                MoveLeftSidebarGroup(index, 0);
                ev.Handled = true;
            };

            var moveUp = new MenuItem();
            moveUp.Header = App.Text("Repository.SidebarGroup.MoveUp");
            moveUp.Icon = this.CreateMenuIcon("Icons.Up");
            moveUp.IsEnabled = prev >= 0;
            moveUp.Click += (_, ev) =>
            {
                MoveLeftSidebarGroup(index, prev);
                ev.Handled = true;
            };

            var moveDown = new MenuItem();
            moveDown.Header = App.Text("Repository.SidebarGroup.MoveDown");
            moveDown.Icon = this.CreateMenuIcon("Icons.Down");
            moveDown.IsEnabled = next >= 0;
            moveDown.Click += (_, ev) =>
            {
                MoveLeftSidebarGroup(index, next + 1);
                ev.Handled = true;
            };

            var moveToBottom = new MenuItem();
            moveToBottom.Header = App.Text("Repository.SidebarGroup.MoveToBottom");
            moveToBottom.Icon = this.CreateMenuIcon("Icons.Bottom");
            moveToBottom.IsEnabled = next >= 0;
            moveToBottom.Click += (_, ev) =>
            {
                MoveLeftSidebarGroup(index, _leftSidebarGroups.Length);
                ev.Handled = true;
            };

            var reset = new MenuItem();
            reset.Header = App.Text("Repository.SidebarGroup.ResetOrder");
            reset.Icon = this.CreateMenuIcon("Icons.Undo");
            reset.IsEnabled = !IsLeftSidebarGroupOrderDefault();
            reset.Click += (_, ev) =>
            {
                ViewModels.Preferences.Instance.Layout.RepositorySidebarGroupOrder = [];
                ApplyLeftSidebarGroupOrder();
                ev.Handled = true;
            };

            var menu = new ContextMenu();
            menu.Items.Add(moveToTop);
            menu.Items.Add(moveUp);
            menu.Items.Add(moveDown);
            menu.Items.Add(moveToBottom);
            menu.Items.Add(new MenuItem() { Header = "-" });
            menu.Items.Add(reset);
            menu.Open(header);
            e.Handled = true;
        }

        private void OnLeftSidebarGroupHeaderPointerPressed(object sender, PointerPressedEventArgs e)
        {
            CancelLeftSidebarGroupDrag();

            if (sender is not ToggleButton header || !e.GetCurrentPoint(header).Properties.IsLeftButtonPressed)
                return;

            // A group is dragged by its header only: the buttons inside it (sort, add...) keep their own clicks.
            if (e.Source is not Visual source || source.FindAncestorOfType<Button>(true) != header)
                return;

            _pressedLeftSidebarGroupHeader = header;
            _leftSidebarGroupDragPos = e.GetPosition(LeftSidebarScroller);
        }

        private void OnLeftSidebarGroupHeaderPointerMoved(object sender, PointerEventArgs e)
        {
            if (_pressedLeftSidebarGroupHeader == null || sender != _pressedLeftSidebarGroupHeader)
                return;

            var header = _pressedLeftSidebarGroupHeader;
            var pos = e.GetPosition(LeftSidebarScroller);
            if (!_isDraggingLeftSidebarGroup)
            {
                if (!e.GetCurrentPoint(header).Properties.IsLeftButtonPressed)
                {
                    _pressedLeftSidebarGroupHeader = null;
                    return;
                }

                var delta = pos - _leftSidebarGroupDragPos;
                if (delta.X * delta.X + delta.Y * delta.Y < 64)
                    return;

                e.Pointer.Capture(header);
                _leftSidebarGroupDragPointer = e.Pointer;
                _isDraggingLeftSidebarGroup = true;
                header.Opacity = 0.5;

                if (_leftSidebarGroupAutoScrollTimer == null)
                {
                    _leftSidebarGroupAutoScrollTimer = new DispatcherTimer();
                    _leftSidebarGroupAutoScrollTimer.Interval = TimeSpan.FromMilliseconds(30);
                    _leftSidebarGroupAutoScrollTimer.Tick += OnLeftSidebarGroupAutoScrollTick;
                }

                _leftSidebarGroupAutoScrollTimer.Start();
            }

            _leftSidebarGroupDragPos = pos;
            UpdateLeftSidebarGroupDropTarget();
            e.Handled = true;
        }

        private void OnLeftSidebarGroupHeaderPointerReleased(object _, PointerReleasedEventArgs e)
        {
            if (!_isDraggingLeftSidebarGroup)
            {
                _pressedLeftSidebarGroupHeader = null;
                return;
            }

            var header = _pressedLeftSidebarGroupHeader;
            var before = _leftSidebarGroupDropBefore;
            StopLeftSidebarGroupDrag();

            // The header was dropped, not clicked: its group must not be collapsed or expanded.
            e.Handled = true;

            if (before >= 0)
                MoveLeftSidebarGroup(Array.FindIndex(_leftSidebarGroups, g => g.Header == header), before);
        }

        private void OnLeftSidebarGroupHeaderPointerCaptureLost(object sender, PointerCaptureLostEventArgs e)
        {
            if (sender == _pressedLeftSidebarGroupHeader && e.Source == sender)
                CancelLeftSidebarGroupDrag();
        }

        private void OnLeftSidebarGroupAutoScrollTick(object _1, EventArgs _2)
        {
            if (_isDraggingLeftSidebarGroup && AutoScrollLeftSidebar(_leftSidebarGroupDragPos.Y))
                UpdateLeftSidebarGroupDropTarget();
        }

        private void OnLeftSidebarDragOver(object _, DragEventArgs e)
        {
            // The mouse wheel does not work while a branch is being dragged. This event is raised repeatedly, even if the
            // pointer is held still, but much more often while it moves.
            if (!BranchTree.IsDraggingBranch(e) || Environment.TickCount64 - _lastLeftSidebarDragScrollTime < 30)
                return;

            if (AutoScrollLeftSidebar(e.GetPosition(LeftSidebarScroller).Y))
                _lastLeftSidebarDragScrollTime = Environment.TickCount64;
        }

        private bool AutoScrollLeftSidebar(double y)
        {
            // Scroll the sidebar while the dragged item is held near (or beyond) its top or bottom edge.
            const double edge = 32;
            var height = LeftSidebarScroller.Viewport.Height;
            var step = 0.0;
            if (y < edge)
                step = Math.Max(-24, (y - edge) / 2);
            else if (y > height - edge)
                step = Math.Min(24, (y - height + edge) / 2);

            var offset = LeftSidebarScroller.Offset;
            var target = Math.Clamp(offset.Y + step, 0, Math.Max(0, LeftSidebarScroller.Extent.Height - height));
            if (Math.Abs(target - offset.Y) < 0.5)
                return false;

            LeftSidebarScroller.Offset = offset.WithY(target);
            return true;
        }

        private void UpdateLeftSidebarGroupDropTarget()
        {
            // Drop before the first group whose header is below the pointer, or after the last one.
            var y = _leftSidebarGroupDragPos.Y + LeftSidebarScroller.Offset.Y;
            var before = _leftSidebarGroups.Length;
            var line = 0.0;
            for (var i = 0; i < _leftSidebarGroups.Length; i++)
            {
                var (_, header, content) = _leftSidebarGroups[i];
                if (!header.IsVisible)
                    continue;

                if (y < header.Bounds.Top + header.Bounds.Height * 0.5)
                {
                    before = i;
                    line = header.Bounds.Top;
                    break;
                }

                line = content.IsVisible ? content.Bounds.Bottom : header.Bounds.Bottom;
            }

            // Dropping the group right where it already is changes nothing: show no target then.
            var from = Array.FindIndex(_leftSidebarGroups, g => g.Header == _pressedLeftSidebarGroupHeader);
            var next = FindVisibleLeftSidebarGroup(from + 1, 1);
            if (from < 0 || before == from || before == (next < 0 ? _leftSidebarGroups.Length : next))
            {
                _leftSidebarGroupDropBefore = -1;
                LeftSidebarGroupDropIndicator.IsVisible = false;
                return;
            }

            _leftSidebarGroupDropBefore = before;

            var indicatorY = Math.Max(0, line - 1);
            if (LeftSidebarGroupDropIndicator.RenderTransform is TranslateTransform translate)
                translate.Y = indicatorY;
            else
                LeftSidebarGroupDropIndicator.RenderTransform = new TranslateTransform(0, indicatorY);

            LeftSidebarGroupDropIndicator.IsVisible = true;
        }

        private void StopLeftSidebarGroupDrag()
        {
            if (_isDraggingLeftSidebarGroup)
                _pressedLeftSidebarGroupHeader?.ClearValue(OpacityProperty);

            _leftSidebarGroupAutoScrollTimer?.Stop();
            LeftSidebarGroupDropIndicator.IsVisible = false;
            _leftSidebarGroupDropBefore = -1;
            _isDraggingLeftSidebarGroup = false;
            _pressedLeftSidebarGroupHeader = null;
            _leftSidebarGroupDragPointer = null;
        }

        private void CancelLeftSidebarGroupDrag()
        {
            var pointer = _isDraggingLeftSidebarGroup ? _leftSidebarGroupDragPointer : null;
            StopLeftSidebarGroupDrag();

            // Let go of the pointer, so that releasing the button later does not click the header either.
            pointer?.Capture(null);
        }

        private void OnOpenSortLocalBranchMenu(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && DataContext is ViewModels.Repository repo)
            {
                var isSortByName = repo.IsSortingLocalBranchByName;
                var byNameAsc = new MenuItem();
                byNameAsc.Header = App.Text("Repository.BranchSort.ByName");
                if (isSortByName)
                    byNameAsc.Icon = this.CreateMenuIcon("Icons.Check");
                byNameAsc.Click += (_, ev) =>
                {
                    if (!isSortByName)
                        repo.IsSortingLocalBranchByName = true;
                    ev.Handled = true;
                };

                var byCommitterDate = new MenuItem();
                byCommitterDate.Header = App.Text("Repository.BranchSort.ByCommitterDate");
                if (!isSortByName)
                    byCommitterDate.Icon = this.CreateMenuIcon("Icons.Check");
                byCommitterDate.Click += (_, ev) =>
                {
                    if (isSortByName)
                        repo.IsSortingLocalBranchByName = false;
                    ev.Handled = true;
                };

                var menu = new ContextMenu();
                menu.Placement = PlacementMode.BottomEdgeAlignedLeft;
                menu.Items.Add(byNameAsc);
                menu.Items.Add(byCommitterDate);
                menu.Open(button);
            }

            e.Handled = true;
        }

        private void OnOpenSortRemoteBranchMenu(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && DataContext is ViewModels.Repository repo)
            {
                var isSortByName = repo.IsSortingRemoteBranchByName;
                var byNameAsc = new MenuItem();
                byNameAsc.Header = App.Text("Repository.BranchSort.ByName");
                if (isSortByName)
                    byNameAsc.Icon = this.CreateMenuIcon("Icons.Check");
                byNameAsc.Click += (_, ev) =>
                {
                    if (!isSortByName)
                        repo.IsSortingRemoteBranchByName = true;
                    ev.Handled = true;
                };

                var byCommitterDate = new MenuItem();
                byCommitterDate.Header = App.Text("Repository.BranchSort.ByCommitterDate");
                if (!isSortByName)
                    byCommitterDate.Icon = this.CreateMenuIcon("Icons.Check");
                byCommitterDate.Click += (_, ev) =>
                {
                    if (isSortByName)
                        repo.IsSortingRemoteBranchByName = false;
                    ev.Handled = true;
                };

                var menu = new ContextMenu();
                menu.Placement = PlacementMode.BottomEdgeAlignedLeft;
                menu.Items.Add(byNameAsc);
                menu.Items.Add(byCommitterDate);
                menu.Open(button);
            }

            e.Handled = true;
        }

        private void OnOpenSortTagMenu(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && DataContext is ViewModels.Repository repo)
            {
                var isSortByName = repo.IsSortingTagsByName;
                var byCreatorDate = new MenuItem();
                byCreatorDate.Header = App.Text("Repository.Tags.OrderByCreatorDate");
                if (!isSortByName)
                    byCreatorDate.Icon = this.CreateMenuIcon("Icons.Check");
                byCreatorDate.Click += (_, ev) =>
                {
                    if (isSortByName)
                        repo.IsSortingTagsByName = false;
                    ev.Handled = true;
                };

                var byName = new MenuItem();
                byName.Header = App.Text("Repository.Tags.OrderByName");
                if (isSortByName)
                    byName.Icon = this.CreateMenuIcon("Icons.Check");
                byName.Click += (_, ev) =>
                {
                    if (!isSortByName)
                        repo.IsSortingTagsByName = true;
                    ev.Handled = true;
                };

                var menu = new ContextMenu();
                menu.Placement = PlacementMode.BottomEdgeAlignedLeft;
                menu.Items.Add(byName);
                menu.Items.Add(byCreatorDate);
                menu.Open(button);
            }

            e.Handled = true;
        }

        private async void OnPruneWorktrees(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo)
                await repo.PruneWorktreesAsync();

            e.Handled = true;
        }

        private void OnRemoveSelectedHistoryFilter(object sender, RoutedEventArgs e)
        {
            if (DataContext is ViewModels.Repository repo && sender is Button { DataContext: Models.HistoryFilter filter })
                repo.RemoveHistoryFilter(filter);

            e.Handled = true;
        }

        private async void OnBisectCommand(object sender, RoutedEventArgs e)
        {
            if (sender is Button button &&
                DataContext is ViewModels.Repository { IsBisectCommandRunning: false } repo &&
                repo.CanCreatePopup())
                await repo.ExecBisectCommandAsync(button.Tag as string);

            e.Handled = true;
        }

        private void OnRightPagePropertyChanged(object sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == Control.IsVisibleProperty && sender is Control page)
            {
                var diffViewer = page.FindDescendantOfType<DiffView>();
                diffViewer?.ToggleHotkeyBindings(page.IsVisible);
            }
        }

        private void CalculateSidebarWidth()
        {
            var layout = ViewModels.Preferences.Instance.Layout;
            if (_isCommitSearchPanelVisible)
            {
                SidebarMinWidth = 200;
                SidebarWidth = new GridLength(layout.RepositorySearchCommitWidth, GridUnitType.Pixel);
            }
            else if (_isNormalSidebarVisible)
            {
                SidebarMinWidth = 200;
                SidebarWidth = new GridLength(layout.RepositorySidebarWidth, GridUnitType.Pixel);
            }
            else
            {
                SidebarMinWidth = 0;
                SidebarWidth = new GridLength(0, GridUnitType.Pixel);
            }
        }

        private readonly (string Id, ToggleButton Header, Control Content)[] _defaultLeftSidebarGroups;
        private readonly (string Id, ToggleButton Header, Control Content)[] _leftSidebarGroups;
        private ToggleButton _pressedLeftSidebarGroupHeader = null;
        private IPointer _leftSidebarGroupDragPointer = null;
        private Point _leftSidebarGroupDragPos;
        private long _lastLeftSidebarDragScrollTime = 0;
        private bool _isDraggingLeftSidebarGroup = false;
        private int _leftSidebarGroupDropBefore = -1;
        private DispatcherTimer _leftSidebarGroupAutoScrollTimer = null;
        private bool _isNormalSidebarVisible = true;
        private bool _isCommitSearchPanelVisible = false;
        private double _sidebarMinWidth = 200;
        private GridLength _sidebarWidth;
    }
}
