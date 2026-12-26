using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AstraBrew_Launcher.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI;
using WinRT.Interop;

namespace AstraBrew_Launcher.Views
{
    public sealed partial class ResourcesPage
    {
        // ==================== 加载 ====================

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (!_hooked)
            {
                TavernInstances.Changed += OnEnvironmentChanged;
                TavernRuntime.Changed += OnEnvironmentChanged;
                LanguageSwitch.LanguageChanged += OnLanguageChanged;
                LibraryWatcher.AnyChanged += OnLibraryFilesChanged;
                _hooked = true;
            }

            LibraryCache.RefreshChats(onlyIfStale: true);
            _lastRunState = TavernRuntime.State.State;

            UpdateTargetChrome();
            long loadTicks = Stopwatch.GetTimestamp();
            _ = ReloadAsync(keepSelection: true).ContinueWith(
                _ => RuntimeLog.Info($"res.page loaded ms={Stopwatch.GetElapsedTime(loadTicks).TotalMilliseconds:F0}"),
                TaskScheduler.FromCurrentSynchronizationContext());
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (!_hooked)
            {
                return;
            }

            TavernInstances.Changed -= OnEnvironmentChanged;
            TavernRuntime.Changed -= OnEnvironmentChanged;
            LanguageSwitch.LanguageChanged -= OnLanguageChanged;
            LibraryWatcher.AnyChanged -= OnLibraryFilesChanged;
            _hooked = false;

            _reloadCts?.Cancel();
            _reloadCts?.Dispose();
            _reloadCts = null;
            ++_loadGeneration;
            EndLoading();
            _searchDebounce.Stop();
        }

        /// <summary>
        /// 换语言：页面上的行与详情都是「读磁盘时拼好的字符串」，
        /// <c>Loc</c> 刷不到，所以整页按当前分类重读一遍（保留选中项）。
        /// </summary>
        private void OnLanguageChanged(object? sender, EventArgs e)
        {
            // 快照里存着「解析时按当时语言拼好的字符串」，换语言必须整份重读
            LibraryCache.Invalidate();
            UpdateTargetChrome();
            _ = ReloadAsync(keepSelection: true);
        }

        /// <summary>
        /// 静态资源文件被外部改动（用户用别的编辑器改了角色卡 / 世界书 / 预设）。
        /// 事件在后台线程：回 UI 线程后失效快照并重读，选中项尽量保留。
        /// </summary>
        private void OnLibraryFilesChanged(object? sender, EventArgs e)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!_ready || !IsLoaded)
                {
                    return;
                }

                _ = ReloadAsync(keepSelection: true);
            });
        }

        private TavernRunState _lastRunState;
        private LibrarySnapshot? _displayed;
        private string? _importPath;
        private bool TargetValid => !_loading && _displayed != null &&
            StringComparer.OrdinalIgnoreCase.Equals(_userRoot, TavernLibrary.UserDirectory());

        private void OnEnvironmentChanged(object? sender, EventArgs e)
        {
            UpdateTargetChrome();
            bool stateChanged = _lastRunState != TavernRuntime.State.State;
            _lastRunState = TavernRuntime.State.State;
            if (StringComparer.OrdinalIgnoreCase.Equals(_userRoot, TavernLibrary.UserDirectory()))
            {
                if (!stateChanged && (_loading || LibraryCache.TryGet(_userRoot, out _))) return;
                if (stateChanged && _lastRunState is TavernRunState.Starting or TavernRunState.Stopping) return;
            }
            _ = ReloadAsync(keepSelection: true);
        }

        private void UpdateTargetChrome()
        {
            TavernInstance instance = TavernInstances.Current;
            TargetInstanceChipText.Text = $"{instance.KindLabel} · {instance.KernelLabel}";
        }

        /// <summary>
        /// 把资源读进四张表。数据来自 <see cref="LibraryCache"/>（内存快照 + 单飞加载）：
        /// 命中时是 0 次磁盘 IO，未命中才会真正扫盘。
        /// 连点刷新 / 事件连发时用代数令牌丢弃过期结果，避免旧数据覆盖新数据。
        /// </summary>
        private async Task ReloadAsync(bool keepSelection = false)
        {
            long startTicks = Stopwatch.GetTimestamp();
            int generation = ++_loadGeneration;

            _reloadCts?.Cancel();
            _reloadCts?.Dispose();
            var cts = _reloadCts = new CancellationTokenSource();
            var root = TavernLibrary.UserDirectory();
            bool changed = !StringComparer.OrdinalIgnoreCase.Equals(_userRoot, root);
            if (changed)
            {
                _displayed = null;
                _importPath = null;
                _characters = Array.Empty<CharacterDetail>();
                _worldBooks = Array.Empty<WorldBookDetail>();
                _archives = Array.Empty<ChatArchive>();
                _chats = Array.Empty<ChatDetail>();
                _presets = Array.Empty<PresetDetail>();
                _selectedCharacter = _selectedWorldBook = _selectedChat = _selectedPreset = null;
                _query = SearchBox.Text = string.Empty;
                _userRoot = root;
                ComputeStats();
                ApplyTabChrome();
                RefreshRows();
                ShowDetailForSelection();
                ResourceList.ItemsSource = null;
                DetailActions.Visibility = DetailScroll.Visibility = Visibility.Collapsed;
                keepSelection = false;
            }
            BeginLoading();
            EmptyImport.IsEnabled = ImportButton.IsEnabled = WorkbenchButton.IsEnabled = DeleteResource.IsEnabled = ResourceList.IsEnabled = false;
            try
            {
                var request = LibraryCache.EnsureLoadedAsync(root);
                var snapshot = await request.WaitAsync(cts.Token);
                if (generation != _loadGeneration || !IsLoaded || cts.IsCancellationRequested) return;
                if (!LibraryCache.Current(request) || !StringComparer.OrdinalIgnoreCase.Equals(root, TavernLibrary.UserDirectory()))
                {
                    _ = ReloadAsync(keepSelection);
                    return;
                }
                if (ReferenceEquals(snapshot, _displayed)) return;
                ApplySnapshot(snapshot, keepSelection, startTicks);
                _displayed = snapshot.Error == null ? snapshot : null;
            }
            catch (OperationCanceledException)
            {
                // 服务层刚作废的扫描不算读取失败；当前页面仍在等待时转接新一轮。
                if (!cts.IsCancellationRequested && generation == _loadGeneration && IsLoaded)
                    _ = ReloadAsync(keepSelection);
            }
            catch (Exception ex)
            {
                if (generation == _loadGeneration && IsLoaded)
                    Notify(L.Get("Res.Notify.ReadFail"), ex.Message, NotifySeverity.Error);
            }
            finally
            {
                if (generation == _loadGeneration)
                {
                    EndLoading();
                    EmptyImport.IsEnabled = ImportButton.IsEnabled = !_busy && TargetValid;
                    WorkbenchButton.IsEnabled = DeleteResource.IsEnabled = ResourceList.IsEnabled = TargetValid;
                }
            }
        }

        private void ApplySnapshot(LibrarySnapshot snapshot, bool keepSelection, long startTicks)
        {
            using var trace = new PerformanceTrace("library.display");
            if (!ReferenceEquals(snapshot.Characters, _displayed?.Characters))
                _characters = new ProjectedList<CharacterCard, CharacterDetail>(snapshot.Characters, ToDetail);
            if (!ReferenceEquals(snapshot.Worlds, _displayed?.Worlds))
                _worldBooks = new ProjectedList<WorldBook, WorldBookDetail>(snapshot.Worlds, book => ToDetail(book, snapshot.UserRoot));
            _archives = snapshot.Chats;
            if (!ReferenceEquals(snapshot.Chats, _displayed?.Chats))
                _chats = new ProjectedList<ChatArchive, ChatDetail>(snapshot.Chats, ToDetail);
            if (!ReferenceEquals(snapshot.Presets, _displayed?.Presets))
                _presets = new ProjectedList<PresetFile, PresetDetail>(snapshot.Presets, ToDetail);

            _selectedCharacter = Restore(snapshot.Characters, _displayed?.Characters, _selectedCharacter,
                _tab == TabKind.Characters ? _importPath : null, item => item.FullPath);
            _selectedWorldBook = Restore(snapshot.Worlds, _displayed?.Worlds, _selectedWorldBook,
                _tab == TabKind.WorldBooks ? _importPath : null, item => item.FullPath);
            _selectedChat = Restore(snapshot.Chats, _displayed?.Chats, _selectedChat,
                _tab == TabKind.Chats ? _importPath : null, item => item.FullPath);
            _selectedPreset = Restore(snapshot.Presets, _displayed?.Presets, _selectedPreset,
                _tab == TabKind.Presets ? _importPath : null, item => item.FullPath);

            int? Restore<T>(IReadOnlyList<T> items, IReadOnlyList<T>? old, int? selected, string? imported, Func<T, string> path)
            {
                if (imported == null && keepSelection && ReferenceEquals(items, old)) return selected;
                if (imported == null && keepSelection && old != null && selected is int i && i >= 0 && i < old.Count)
                    imported = path(old[i]);
                if (imported == null) return null;
                for (int index = 0; index < items.Count; index++)
                    if (StringComparer.OrdinalIgnoreCase.Equals(path(items[index]), imported)) return index;
                return null;
            }
            ComputeStats(snapshot);

            ApplyTabChrome();
            EnsureSelection();
            RefreshRows();
            ShowDetailForSelection();
            if (_importPath != null && _selectedRow != null) ResourceList.ScrollIntoView(_selectedRow);
            _importPath = null;

            RuntimeLog.Info(
                $"res.load chars={_characters.Count} worlds={_worldBooks.Count} chats={_chats.Count} presets={_presets.Count} " +
                $"ms={Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds:F0}");

            if (snapshot.Error is not null)
            {
                Notify(L.Get("Res.Notify.ReadFail"), snapshot.Error, NotifySeverity.Error);
            }
        }

        /// <summary>
        /// 摘要与分组计数只在数据变化时算一次：搜索每敲一个字符都重算 Sum/Count(Distinct)
        /// 是纯浪费，数据没变结果也不会变。
        /// </summary>
        private void ComputeStats(LibrarySnapshot? snapshot = null)
        {
            if (snapshot == null)
            {
                _charactersBytes = _worldsBytes = _presetsBytes = _chatGroups = 0;
                _chatGroupCounts.Clear();
                return;
            }
            _charactersBytes = snapshot.Characters.Sum(item => item.Bytes);
            _worldsBytes = snapshot.Worlds.Sum(item => item.Bytes);
            _presetsBytes = snapshot.Presets.Sum(item => item.Bytes);

            if (!ReferenceEquals(snapshot.Chats, _displayed?.Chats))
            {
                _chatGroupCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (ChatArchive chat in snapshot.Chats)
                    _chatGroupCounts[chat.Group] = _chatGroupCounts.GetValueOrDefault(chat.Group) + 1;
                _chatGroups = _chatGroupCounts.Count;
            }
        }

        private void BeginLoading()
        {
            _loading = true;
            LoadRing.Visibility = Visibility.Collapsed;
            LoadRing.IsActive = false;
            _loadRingTimer.Stop();
            _loadRingTimer.Start();
        }

        private void EndLoading()
        {
            _loading = false;
            _loadRingTimer.Stop();

            if (LoadRing is null)
            {
                return;
            }

            LoadRing.IsActive = false;
            LoadRing.Visibility = Visibility.Collapsed;
        }

    }
}
