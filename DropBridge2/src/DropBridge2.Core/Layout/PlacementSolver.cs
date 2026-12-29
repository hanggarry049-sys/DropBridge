using DropBridge2.Core.Geometry;
using DropBridge2.Core.Model;

namespace DropBridge2.Core.Layout;

/// <summary>
/// 分层落位（FR-14 的"无锚点例外" / FR-25「整理排列」）。
/// <para>
/// **这是 ρ 的唯一来源。** 需求里说得很直白：8px/h 的漂移漂不出分层，
/// 分层必须在**布局**里形成 —— 按 <c>w</c> 从大到小依次落位（w 大 = 半径小），
/// 小泡先占内层，大泡后放只能堆到外圈，年轮是这么长出来的。
/// </para>
/// <para>
/// 每颗的选点偏好从强到弱：**贴住邻居**（gap→0，刚好压入 20%）→ **贴在更多邻居中间**
/// （凹陷处，这样是 2D 铺开而不是串成一条链）→ **离角心近**（整簇紧凑，不铺满扇区）。
/// </para>
/// </summary>
public static class PlacementSolver
{
    /// <summary>扇形内每层扫多少条角度射线。</summary>
    public const int AngleSamples = 72;

    /// <summary>搜索步数上限（半径方向）。步长 ≈ R_f/60。</summary>
    private const int MaxRadiusSteps = 72;

    /// <summary>
    /// 就地落位：**只动 <paramref name="hasAnchor"/> 为 false 的那些**，已锚定的泡当障碍。
    /// 三个数组等长，原地修改。
    /// </summary>
    public static void Place(double[] xs, double[] ys, double[] rs, bool[] hasAnchor,
                             SectorFrame frame, AppSettings settings)
    {
        int n = xs.Length;
        if (n == 0) return;

        // 已锚定的先压实一次（改尺寸/改角落之后它们可能压在一起）
        var anchoredIdx = Enumerable.Range(0, n).Where(i => hasAnchor[i]).ToArray();
        if (anchoredIdx.Length > 1)
        {
            double[] ax = anchoredIdx.Select(i => xs[i]).ToArray();
            double[] ay = anchoredIdx.Select(i => ys[i]).ToArray();
            double[] ar = anchoredIdx.Select(i => rs[i]).ToArray();
            LayoutSolver.Solve(ax, ay, ar, frame);
            for (int k = 0; k < anchoredIdx.Length; k++)
            {
                xs[anchoredIdx[k]] = ax[k];
                ys[anchoredIdx[k]] = ay[k];
            }
        }

        // 待落位：按 w 降序（小泡先占内层）。半径与 w 一一对应，所以等效于按半径升序。
        var order = Enumerable.Range(0, n)
            .Where(i => !hasAnchor[i])
            .OrderByDescending(i => GeometryMath.GravityWeight(rs[i], settings.GravityZeroRadius,
                                                              settings.GravityWeightMax, settings.GravityWeightMin))
            .ThenByDescending(i => rs[i])
            .ThenBy(i => i)
            .ToList();

        if (order.Count == 0) return;

        var placed = new List<int>(anchoredIdx);
        double step = Math.Max(4.0, frame.Rf / 60.0);

        foreach (int i in order)
        {
            Vec2 q = FindSlot(i, xs, ys, rs, placed, frame, step);
            xs[i] = q.X;
            ys[i] = q.Y;
            placed.Add(i);
        }

        // 最后整体收一遍（搜索保证不重叠，但边界与连锁效应要兜）
        LayoutSolver.Solve(xs, ys, rs, frame);

        // 再压紧一次：只靠"找空位"摆出来是一条沿对角线的带子，
        // 往角心挤一遍才会收成原型的那个"细胞团"（大泡被推到弧上，小的留在角里）
        Compact(xs, ys, rs, hasAnchor, frame);
    }

    /// <summary>
    /// 整簇朝角心压紧（FR-25 的收尾，原型 <c>packHome</c> 的口径）。
    /// <para>
    /// 只动无锚点的泡：每轮朝角心挪固定步长，再解一遍重叠。挤不动的沿接触链让位，
    /// 大泡最后被推上弧 —— 年轮形状是挤出来的，不是画出来的。
    /// </para>
    /// <para>
    /// 收敛前必须**停掉拉力再解一遍**：恒压平衡态里还压着 5~8px 互吞（原型实测 25 颗 7.8px），
    /// 收尾解一次能压到 0.25px 以下。
    /// </para>
    /// </summary>
    private static void Compact(double[] xs, double[] ys, double[] rs, bool[] hasAnchor, SectorFrame frame)
    {
        const double packStep = 2.2;
        const int maxRounds = 80;

        int n = xs.Length;
        var compactSolve = new SolveOptions { MaxIterations = 24 };   // 每轮快速近似，最后再精解

        int still = 0;
        for (int round = 0; round < maxRounds; round++)
        {
            double moved = 0;

            for (int i = 0; i < n; i++)
            {
                if (hasAnchor[i]) continue;

                var q = new Vec2(xs[i], ys[i]);
                double len = q.Length;
                if (len < 1e-6) continue;

                var target = q.WithLength(Math.Max(0, len - packStep));
                Vec2 clamped = frame.ClampInto(target, rs[i]);

                moved += q.DistanceTo(clamped);
                xs[i] = clamped.X;
                ys[i] = clamped.Y;
            }

            LayoutSolver.Solve(xs, ys, rs, frame, compactSolve);

            if (moved < 0.05)
            {
                if (++still >= 3) break;      // 连续 3 轮挪不动才算堆满
            }
            else
            {
                still = 0;
            }
        }

        // 收尾：停掉拉力，把恒压平衡里压着的互吞解掉。
        // 这里用比默认更严的容差（0.05 而不是 0.3）：落位结果会被后续 Place 再解一遍
        // （改尺寸 / 换角落时的"已锚定压实"），残差 0.3 的话那一遍还会再挪 0.1px 以上，
        // 实测会把「全锚定时不该动」的用例顶破。
        LayoutSolver.Solve(xs, ys, rs, frame, new SolveOptions { Tolerance = 0.05, MaxIterations = 240 });
    }

    /// <summary>为一颗无锚点泡找位置：贴着已有邻居、尽量靠内，且必须在合法域内。</summary>
    private static Vec2 FindSlot(int index, double[] xs, double[] ys, double[] rs, List<int> placed,
                                 SectorFrame frame, double step)
    {
        double r = rs[index];
        double wallLimit = GeometryMath.CenterLimit(r, frame.WallPress);
        double minLen = wallLimit * Math.Sqrt(2);
        // 自动找空位时为整圆留足空间，保留外圈余量供后续挤压。
        double maxLen = Math.Max(0, frame.Rf - r);

        if (maxLen <= minLen)
        {
            // 极端参数（扇区过小 / 泡过大）：贴到墙角，交给最后的 Solve 兜
            return new Vec2(wallLimit, wallLimit);
        }

        Vec2 best = new(wallLimit, wallLimit);
        double bestScore = double.PositiveInfinity;
        bool found = false;

        Vec2 fallback = best;
        double fallbackGap = double.NegativeInfinity;

        // 半径方向从内到外单调扫（第一版是围绕 targetLen 的 ±zoom，覆盖不到整个扇区）
        int steps = Math.Min(MaxRadiusSteps, (int)Math.Ceiling((maxLen - minLen) / step));

        for (int k = 0; k <= steps; k++)
        {
            double len = Math.Min(maxLen, minLen + k * step);

            for (int ai = 0; ai < AngleSamples; ai++)
            {
                double ang = Math.PI / 2 * ai / (AngleSamples - 1);
                var q = new Vec2(len * Math.Cos(ang), len * Math.Sin(ang));
                if (q.X < wallLimit - 1e-6 || q.Y < wallLimit - 1e-6) continue;

                (double gap, int contacts) = ProbeSlot(q, r, xs, ys, rs, placed);
                if (gap > fallbackGap)
                {
                    fallbackGap = gap;
                    fallback = q;
                }
                if (gap < 0) continue;      // 压进去了

                // 三个偏好，从强到弱：
                // ① 贴住邻居（gap→0 = 刚好压入 20%，才挤得成一团）
                // ② 贴在**更多**邻居中间（凹陷处，这样是 2D 铺开而不是串成一条链）
                // ③ 离角心近一点，让整簇紧凑而不是铺满扇区
                double score = 3.0 * Math.Min(gap, 2 * r)
                             - 2.0 * contacts
                             + 0.05 * (len - minLen);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = q;
                    found = true;
                }
            }
        }

        return found ? best : fallback;
    }

    /// <summary>
    /// 到最近的"已占位泡"还剩多少余量（负 = 已经压进去），以及**挨着几颗**
    /// （gap 小于 <c>contactTolerance</c> 就算接触）。
    /// </summary>
    private static (double Gap, int Contacts) ProbeSlot(Vec2 q, double r, double[] xs, double[] ys,
                                                        double[] rs, List<int> placed)
    {
        const double contactTolerance = 1.0;

        double worst = double.PositiveInfinity;
        int contacts = 0;

        foreach (int j in placed)
        {
            double d = Math.Sqrt((q.X - xs[j]) * (q.X - xs[j]) + (q.Y - ys[j]) * (q.Y - ys[j]));
            double gap = d - GeometryMath.MinDist(r, rs[j]);

            if (gap < 0) return (gap, contacts);      // 一压进去就没戏，不用再算
            if (gap < contactTolerance) contacts++;
            if (gap < worst) worst = gap;
        }

        return (double.IsPositiveInfinity(worst) ? 1e9 : worst, contacts);
    }
}
