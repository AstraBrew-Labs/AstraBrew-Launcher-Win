namespace AstraBrew_Launcher.Services
{
    public enum TavernRunState
    {
        NotStarted,
        Starting,
        Running,
        Stopping,
        Stopped,
        Failed,
    }

    internal enum LaunchBlock { None, Instance, Dependencies, Runtime }

    internal readonly record struct TavernActionState(TavernRunState State, LaunchBlock Block)
    {
        internal bool Busy => State is TavernRunState.Starting or TavernRunState.Stopping;
        internal bool CanStart => !Busy && Block == LaunchBlock.None;
        internal bool CanStop => State == TavernRunState.Running;
        internal string ActionKey => State switch
        {
            TavernRunState.Starting => "Dashboard.Service.Starting",
            TavernRunState.Stopping => "Dashboard.Service.Stopping",
            _ when Block == LaunchBlock.Instance => "Dashboard.Action.NeedInstance",
            _ when Block == LaunchBlock.Dependencies => "Dashboard.Action.NeedDeps",
            _ when Block == LaunchBlock.Runtime => "Dashboard.Action.NeedRuntime",
            TavernRunState.Failed => "Dashboard.Action.RetryStart",
            TavernRunState.Running => "Dashboard.Action.Restart",
            _ => "Dashboard.Action.Start"
        };

        internal static TavernActionState Evaluate(TavernRunState state, bool installed, bool dependencies, bool runtime) =>
            new(state, !installed ? LaunchBlock.Instance : !dependencies ? LaunchBlock.Dependencies :
                !runtime ? LaunchBlock.Runtime : LaunchBlock.None);
    }
}
