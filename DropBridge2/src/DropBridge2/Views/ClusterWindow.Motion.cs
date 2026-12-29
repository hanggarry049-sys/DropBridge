using System.Diagnostics;
using DropBridge2.Core.Interaction;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Model;

namespace DropBridge2.Views;

internal sealed partial class ClusterWindow
{
    private readonly InteractionMachine _input = new();
    private readonly Stopwatch _clock = new();
    private MotionPlan? _motion;
    private double _frameTime;
    public bool Busy => IsDragging || _input.State is InteractionState.Armed or InteractionState.PassThrough;
    public bool Pointing => _hoverView is not null;

    private Pose Displayed(BridgeItem item) =>
        _motion?.At(item, _frameTime) ?? Pose.Of(item);

    private void StopReplay()
    {
        _motion = null;
        _clock.Reset();
        _replayTimer.Stop();
        _input.Fire(InteractionEvent.SettleFinished);
    }

    private void Present(SettleOutcome outcome, bool animate = true, bool release = false)
    {
        StopReplay();
        if (animate && outcome.NeedsReplay && outcome.Motions.Count > 0)
        {
            _motion = new MotionPlan(outcome, _settings.SettleMs, release);
            _frameTime = 0;
            _input.Fire(InteractionEvent.SettleStarted);
            _clock.Start();
            _replayTimer.Start();
        }
        Render();
    }

    private void OnReplayTick(object? sender, EventArgs e)
    {
        _frameTime = _clock.Elapsed.TotalMilliseconds;
        if (_motion is null || _frameTime >= _motion.DurationMs) StopReplay();
        Render();
    }

    public void SettleAndShow(TimeSpan away) => Present(_service.Settle(away));

    public void Tidy()
    {
        Present(_service.Tidy(), false);
        ItemsChanged?.Invoke();
    }

    public void ApplySettings()
    {
        StopReplay();
        Relayout();
        Present(_service.ArrangeAfterSettings(), false);
    }
}
