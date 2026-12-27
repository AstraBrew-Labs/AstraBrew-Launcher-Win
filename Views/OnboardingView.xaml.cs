using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AstraBrew_Launcher.Services;
using AstraBrew_Launcher.Views.Onboarding;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace AstraBrew_Launcher.Views
{
    /// <summary>先选内核，再进入对应的五步引导。首屏不会切换实例或探测旧数据。</summary>
    public sealed partial class OnboardingView : UserControl
    {
        private readonly record struct Stage(IOnboardingStep Panel, string Heading, string Rail);
        private readonly OnboardingRailItem[] _rail;
        private readonly Stage[] _silly;
        private readonly Stage[] _tauri;
        private readonly IOnboardingStep[] _panels;
        private Stage[] _route = [];
        private int _step; // 0 是欢迎页，不是已完成的步骤
        private bool _closing;
        private CancellationTokenSource? _stepToken;
        private IOnboardingStep? Current => _step == 0 ? null : _route[_step - 1].Panel;

        public event EventHandler<OnboardingResult>? Finished;

        public OnboardingView()
        {
            InitializeComponent();
            // 以内容区实际宽度换行，兼容启动器自己的界面缩放，不修改窗口尺寸。
            SizeChanged += (_, e) =>
            {
                VisualStateManager.GoToState(this, e.NewSize.Width < 820 ? "Compact" : "Wide", false);
                VisualStateManager.GoToState(this, e.NewSize.Width < 570 ? "Stacked" : "SideBySide", false);
                VisualStateManager.GoToState(this, e.NewSize.Height < 580 ? "Short" : "Tall", false);
            };
            _rail = [Rail1, Rail2, Rail3, Rail4, Rail5];
            // ST 测速需要 Git；TT 可以直接查询发布列表，不需要先安装任何工具。
            _silly = [
                new(Step1, "Setup.Step1", "Setup.Rail.Step1"),
                new(Step3, "Setup.Step3", "Setup.Rail.Step3"),
                new(Step2, "Setup.Step2", "Setup.Rail.Step2"),
                new(Step4, "Setup.Step4", "Setup.Rail.Step4"),
                new(Step5, "Setup.Step5", "Setup.Rail.Step5")
            ];
            _tauri = [
                new(Step1, "Setup.TT.Step1", "Setup.Rail.Step1"),
                new(NativeNetwork, "Setup.TT.Step2", "Setup.TT.Step2"),
                new(NativeRuntime, "Setup.TT.Step3", "Setup.TT.Step3"),
                new(NativeInstall, "Setup.TT.Step4", "Setup.TT.Step4"),
                new(NativeConfig, "Setup.TT.Step5", "Setup.TT.Step5")
            ];
            NativeNetwork.Step = 2;
            NativeRuntime.Step = 3;
            NativeConfig.Step = 5;
            _panels = _silly.Concat(_tauri).Select(stage => stage.Panel).Distinct().ToArray();
            foreach (var panel in _panels) panel.StateChanged += Panel_StateChanged;
            Step4.BackToRuntimeRequested += (_, _) => { if (ReferenceEquals(Current, Step4)) GoToStep(2); };
        }

        public void Restart()
        {
            _closing = false;
            Root.Opacity = 1;
            Root.IsHitTestVisible = true;
            ShowWelcome();
            foreach (var panel in _panels) panel.Reset();
        }

        private void ShowWelcome()
        {
            CancelStep();
            _step = 0;
            Journey.Visibility = Visibility.Collapsed;
            Welcome.Visibility = Visibility.Visible;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_step == 0 && !_closing)
                    (_route == _tauri || (_route.Length == 0 && TavernInstances.IsTauri) ? TauriChoice : SillyChoice)
                        .Focus(FocusState.Programmatic);
            });
        }

        private void Engine_Click(object sender, RoutedEventArgs e)
        {
            if (_closing || _step != 0) return;
            bool native = ReferenceEquals(sender, TauriChoice);
            _route = native ? _tauri : _silly;
            EngineName.Text = native ? "TauriTavern" : "SillyTavern";
            Step1.IsTauri = native;
            for (int i = 0; i < _route.Length; i++)
            {
                var stage = _route[i];
                _rail[i].TitleKey = stage.Rail + ".Title";
                _rail[i].SubtitleKey = stage.Rail + (native && i > 0 ? ".Short" : ".Subtitle");
            }
            Welcome.Visibility = Visibility.Collapsed;
            Journey.Visibility = Visibility.Visible;
            GoToStep(1);
        }

        private void ChangeEngine_Click(object sender, RoutedEventArgs e) => ShowWelcome();

        private void GoToStep(int step)
        {
            if (_closing || step < 1 || step > _route.Length) return;
            CancelStep();
            _step = step;
            Stage stage = _route[step - 1];
            ((FrameworkElement)stage.Panel).Visibility = Visibility.Visible;
            StepEyebrow.Text = L.F("Setup.Step.Eyebrow", step, _route.Length, EngineName.Text);
            StepTitle.Text = L.Get(stage.Heading + ".Title");
            StepDescription.Text = L.Get(stage.Heading + ".Hint");
            if (ReferenceEquals(stage.Panel, NativeConfig)) NativeConfig.ImportedProfile = Step1.ImportedProfile;
            UpdateRail(step);
            _stepToken = new CancellationTokenSource();
            _ = EnterStepAsync(stage.Panel, _stepToken.Token);
            UpdateFooter();
            StepScroller.ChangeView(null, 0, null, true);
            StepScroller.Focus(FocusState.Programmatic);
        }

        private async Task EnterStepAsync(IOnboardingStep panel, CancellationToken token)
        {
            try
            {
                await panel.EnterAsync(token);
            }
            catch (OperationCanceledException)
            {
                // 用户切走了，正常
            }
            catch (Exception ex)
            {
                AppNotify.Error(L.Get("Setup.Notify.Failed.Title"), ex.Message);
            }
        }

        private void CancelStep()
        {
            _stepToken?.Cancel();
            _stepToken?.Dispose();
            _stepToken = null;

            if (Current is { } panel)
            {
                panel.Leave();
                if (!_closing) ((FrameworkElement)panel).Visibility = Visibility.Collapsed;
            }
        }

        private void UpdateRail(int current)
        {
            for (int i = 0; i < _rail.Length; i++)
            {
                int index = i + 1;
                _rail[i].SetState(index == current
                    ? RailState.Active
                    : index < current
                        ? RailState.Done
                        : RailState.Idle);
            }
        }

        private void Panel_StateChanged(object? sender, EventArgs e)
        {
            if (ReferenceEquals(sender, Current) && !_closing)
            {
                UpdateFooter();
            }
        }

        private void UpdateFooter()
        {
            if (Current is not { } panel) return;

            // 环境没装齐时，页脚那颗按钮变成「补全」：点一下就开装，装完自己变回「下一步」。
            // 这样用户不用在页面里再找一遍按钮，也不会对着灰掉的「下一步」干等。
            bool action = panel.WantsPrimaryAction;

            // 长任务进行中：文案换成「处理中…」并转圈。
            // 以前只是把按钮置灰，用户点「创建」之后看不出任何变化，以为没点上。
            bool busy = panel.IsBusy;

            FooterText.Text = L.Get(busy
                ? "Setup.Action.Working"
                : action
                    ? panel.PrimaryActionLabelKey
                    : _step == _route.Length
                        ? "Setup.Action.Finish"
                        : "Setup.Action.Next");

            FooterRing.IsActive = busy;
            FooterRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;

            // 按钮内容换成了 StackPanel，读屏与自动化拿不到文字：显式同步一份名字
            AutomationProperties.SetName(NextButton, FooterText.Text);

            BlockingHint.Text = action || panel.CanContinue || panel.IsBusy ? string.Empty : panel.BlockingReason ?? string.Empty;
            NextButton.IsEnabled = !busy && (action || panel.CanContinue);

            ToolTipService.SetToolTip(
                NextButton,
                action
                    ? L.Get(panel.PrimaryActionTipKey)
                    : panel.CanContinue ? null : panel.BlockingReason);

            // 网络探测可以随时取消；迁移、安装和写入配置时不可切走。
            bool canLeave = !busy || ReferenceEquals(panel, Step2) || ReferenceEquals(panel, NativeNetwork);
            BackButton.IsEnabled = ChangeEngine.IsEnabled = SkipButton.IsEnabled = canLeave;
        }

        // ==================== 底部操作 ====================

        private async void Next_Click(object sender, RoutedEventArgs e)
        {
            if (_closing || Current is not { IsBusy: false } panel) return;

            // 「补全」只是就地装环境，不进下一步：装完按钮会重算，变成正常的「下一步」
            if (panel.WantsPrimaryAction)
            {
                await panel.PrimaryActionAsync();
                return;
            }

            if (!panel.CanContinue) return;
            if (_step >= _route.Length)
            {
                if (ReferenceEquals(panel, NativeConfig) && !await NativeConfig.ApplyAsync()) return;
                Finish(OnboardingResult.Completed);
                return;
            }

            GoToStep(_step + 1);
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (_step == 1) ShowWelcome();
            else GoToStep(_step - 1);
        }

        private void Skip_Click(object sender, RoutedEventArgs e)
        {
            Finish(OnboardingResult.Skipped);
        }

        /// <summary>
        /// 唯一的收尾入口：先写标记，再淡出并通知 MainWindow。
        /// 两种结束方式（完成 / 跳过）都走这里，保证行为一致。
        /// </summary>
        private void Finish(OnboardingResult result)
        {
            if (_closing)
            {
                return;
            }

            _closing = true;

            CancelStep();

            // 跳过时把「还没走到的步骤」画成虚线槽：淡出只有 180ms，但至少不会让
            // 用户看到一串「已完成」的勾——那是没做过的事。
            if (_step > 0 && result == OnboardingResult.Skipped)
            {
                for (int i = _step - 1; i < _rail.Length; i++)
                {
                    _rail[i].SetState(RailState.Skipped);
                }
            }

            // ★ 标记写入时机
            OnboardingState.MarkCompleted(result);

            Root.IsHitTestVisible = false;

            var fade = new DoubleAnimation
            {
                To = 0,
                Duration = new Duration(TimeSpan.FromMilliseconds(180)),
            };
            Storyboard.SetTarget(fade, Root);
            Storyboard.SetTargetProperty(fade, "(UIElement.Opacity)");

            var storyboard = new Storyboard();
            storyboard.Children.Add(fade);
            storyboard.Completed += (_, _) => Finished?.Invoke(this, result);
            storyboard.Begin();
        }
    }
}
