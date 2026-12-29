using DropBridge2.Core.Geometry;

namespace DropBridge2.Core.Layout;

/// <summary>松手结算 / 漂移后解重叠的参数（FR-10）。</summary>
public sealed class SolveOptions
{
    public static readonly SolveOptions Default = new();

    /// <summary>迭代上限。240 是需求兜底值（原型固定 24 遍实测残留 32.6px）。</summary>
    public int MaxIterations { get; init; } = 240;

    /// <summary>收敛判据：<c>max(minDist − dist) &lt; 0.3px</c>。</summary>
    public double Tolerance { get; init; } = 0.3;

    /// <summary>被钉住的泡下标（用户拖的那颗）；-1 = 不钉。</summary>
    public int PinIndex { get; init; } = -1;

    /// <summary>钉住时允许它自己挪动的上限，`× r`。超过就说明"挤不开"，该放开钉子。</summary>
    public double PinSlipRatio { get; init; } = 0.45;
}

/// <summary>一次求解的结果。</summary>
public readonly record struct SolveResult(
    bool Converged,
    double MaxOverlap,
    int Iterations,
    double MaxDisplacement,
    bool PinReleased)
{
    public override string ToString() =>
        $"{(Converged ? "收敛" : "未收敛")} 残差 {MaxOverlap:F2}px / {Iterations} 轮 / 最大位移 {MaxDisplacement:F2}px"
        + (PinReleased ? " / 已放开钉子" : string.Empty);
}

/// <summary>
/// 就地结算（FR-10 步骤 2、FR-14 的"分离 + 边界"）。
/// <para>
/// **只推不拉**：这里没有任何朝角心的拉力，所以松手后不会被吸回去。
/// </para>
/// 输入是三个等长数组（x / y / r，局部坐标），原地修改。
/// </summary>
public static class LayoutSolver
{
    /// <summary>解重叠 + 边界，带收敛判据。</summary>
    public static SolveResult Solve(double[] xs, double[] ys, double[] rs, SectorFrame frame, SolveOptions? options = null)
    {
        SolveOptions opt = options ?? SolveOptions.Default;
        int n = xs.Length;
        if (n == 0) return new SolveResult(true, 0, 0, 0, false);

        double[] startX = (double[])xs.Clone();
        double[] startY = (double[])ys.Clone();

        int pin = opt.PinIndex >= 0 && opt.PinIndex < n ? opt.PinIndex : -1;
        double pinX = pin >= 0 ? xs[pin] : 0;
        double pinY = pin >= 0 ? ys[pin] : 0;

        bool converged = false;
        double maxOverlap = 0;
        int iter = 0;

        for (iter = 1; iter <= opt.MaxIterations; iter++)
        {
            SeparateOnce(xs, ys, rs, pin);

            for (int i = 0; i < n; i++)
            {
                Vec2 q = frame.ClampInto(new Vec2(xs[i], ys[i]), rs[i]);
                xs[i] = q.X;
                ys[i] = q.Y;
            }

            if (pin >= 0)
            {
                xs[pin] = pinX;
                ys[pin] = pinY;
            }

            maxOverlap = MaxOverlap(xs, ys, rs);
            if (maxOverlap < opt.Tolerance)
            {
                converged = true;
                break;
            }
        }

        double maxDisp = 0;
        for (int i = 0; i < n; i++)
        {
            double d = Math.Sqrt((xs[i] - startX[i]) * (xs[i] - startX[i]) + (ys[i] - startY[i]) * (ys[i] - startY[i]));
            if (d > maxDisp) maxDisp = d;
        }

        return new SolveResult(converged, maxOverlap, iter, maxDisp, false);
    }

    /// <summary>
    /// 带钉子的结算。钉不住（被钉那颗被迫挪超过 <c>PinSlipRatio × r</c> 或收敛不了）→
    /// **放开钉子再收一遍**，宁可让它自己挪几像素，也不能把几十 px 的重叠留给下一帧（FR-10 步骤 3）。
    /// </summary>
    public static SolveResult SolveWithPin(double[] xs, double[] ys, double[] rs, SectorFrame frame,
                                           int pinIndex, SolveOptions? options = null)
    {
        SolveOptions opt = options ?? SolveOptions.Default;
        SolveOptions pinned = WithPin(opt, pinIndex);

        double[] workX = (double[])xs.Clone();
        double[] workY = (double[])ys.Clone();
        SolveResult r = Solve(workX, workY, rs, frame, pinned);

        bool slip = false;
        if (pinIndex >= 0 && pinIndex < rs.Length)
        {
            double slipDist = Math.Sqrt((workX[pinIndex] - xs[pinIndex]) * (workX[pinIndex] - xs[pinIndex])
                                      + (workY[pinIndex] - ys[pinIndex]) * (workY[pinIndex] - ys[pinIndex]));
            slip = slipDist > opt.PinSlipRatio * rs[pinIndex] + 1e-6;
        }

        if (r.Converged && !slip)
        {
            Array.Copy(workX, xs, xs.Length);
            Array.Copy(workY, ys, ys.Length);
            return r;
        }

        // 放开钉子重解一遍（用原起点，不是失败的那份）
        SolveOptions free = WithPin(opt, -1);
        double[] freeX = (double[])xs.Clone();
        double[] freeY = (double[])ys.Clone();
        SolveResult r2 = Solve(freeX, freeY, rs, frame, free);
        Array.Copy(freeX, xs, xs.Length);
        Array.Copy(freeY, ys, ys.Length);
        return r2 with { PinReleased = true };
    }

    private static SolveOptions WithPin(SolveOptions opt, int pin) => new()
    {
        MaxIterations = opt.MaxIterations,
        Tolerance = opt.Tolerance,
        PinIndex = pin,
        PinSlipRatio = opt.PinSlipRatio,
    };

    /// <summary>一轮成对分离。被钉住的那颗承担 0，让位全由别人出。</summary>
    internal static bool SeparateOnce(double[] xs, double[] ys, double[] rs, int pin, bool compressed = false)
    {
        bool changed = false;
        int n = xs.Length;
        for (int i = 0; i < n; i++)
        {
            for (int j = i + 1; j < n; j++)
            {
                double dx = xs[j] - xs[i];
                double dy = ys[j] - ys[i];
                double d2 = dx * dx + dy * dy;
                double minD = GeometryMath.MinDist(rs[i], rs[j]);
                if (compressed) minD -= .35 * Math.Min(rs[i], rs[j]);
                if (d2 >= minD * minD) continue;
                changed = true;

                double d = Math.Sqrt(d2);
                double ux, uy;
                if (d < 1e-9)
                {
                    // 完全重合：用确定性角度拆开，保证可复现（不要随机，否则测试会抖）
                    double ang = ((i * 37 + j * 61) % 360) * Math.PI / 180.0;
                    ux = Math.Cos(ang);
                    uy = Math.Sin(ang);
                }
                else
                {
                    ux = dx / d;
                    uy = dy / d;
                }

                double push = minD - d;
                bool pinnedI = i == pin;
                bool pinnedJ = j == pin;
                double shareI = pinnedI ? 0 : (pinnedJ ? 1 : 0.5);
                double shareJ = pinnedJ ? 0 : (pinnedI ? 1 : 0.5);

                xs[i] -= ux * push * shareI;
                ys[i] -= uy * push * shareI;
                xs[j] += ux * push * shareJ;
                ys[j] += uy * push * shareJ;
            }
        }
        return changed;
    }

    /// <summary>当前最大互吞量：<c>max(minDist − dist)</c>。</summary>
    public static double MaxOverlap(double[] xs, double[] ys, double[] rs)
    {
        double worst = 0;
        int n = xs.Length;
        for (int i = 0; i < n; i++)
        {
            for (int j = i + 1; j < n; j++)
            {
                double dx = xs[j] - xs[i];
                double dy = ys[j] - ys[i];
                double d2 = dx * dx + dy * dy;
                double min = GeometryMath.MinDist(rs[i], rs[j]);
                if (d2 >= min * min) continue;
                double over = min - Math.Sqrt(d2);
                if (over > worst) worst = over;
            }
        }
        return worst;
    }

    /// <summary>所有泡是否都在合法域内（供验收断言用）。</summary>
    public static bool AllLegal(double[] xs, double[] ys, double[] rs, SectorFrame frame, double tol = 0.5)
    {
        for (int i = 0; i < xs.Length; i++)
        {
            if (!frame.IsLegal(new Vec2(xs[i], ys[i]), rs[i], tol)) return false;
        }
        return true;
    }
}
