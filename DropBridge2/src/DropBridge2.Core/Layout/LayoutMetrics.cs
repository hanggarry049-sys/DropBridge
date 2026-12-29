using DropBridge2.Core.Geometry;

namespace DropBridge2.Core.Layout;

/// <summary>布局质量指标（验收 #13「分层 ρ ≥ 0.55」用）。</summary>
public static class LayoutMetrics
{
    /// <summary>
    /// 分层系数：半径与"到角心距离"的 Spearman 秩相关。
    /// 1 = 完全分层（越大越靠弧），0 = 无关系，负 = 反了。
    /// </summary>
    public static double LayeringRho(double[] xs, double[] ys, double[] rs)
    {
        int n = xs.Length;
        if (n < 3) return 0;

        double[] dist = new double[n];
        for (int i = 0; i < n; i++) dist[i] = Math.Sqrt(xs[i] * xs[i] + ys[i] * ys[i]);

        double[] rankR = Rank(rs);
        double[] rankD = Rank(dist);

        double sum = 0;
        for (int i = 0; i < n; i++)
        {
            double diff = rankR[i] - rankD[i];
            sum += diff * diff;
        }
        return 1 - 6 * sum / (n * (double)(n * n - 1));
    }

    /// <summary>
    /// 分层判据（不依赖 ρ 的直观检查）：半径最大的 3 颗，其平均圆心距应明显大于最小的 3 颗。
    /// <para>
    /// 原型踩过的坑：拿"压实后到角和必须变小"当断言会假阳性 —— 大泡被推到弧上，
    /// 终点可能比抖散起点还远。分层只能这么判。
    /// </para>
    /// </summary>
    public static bool IsLayered(double[] xs, double[] ys, double[] rs, int topK = 3)
    {
        int n = xs.Length;
        if (n < topK * 2) topK = Math.Max(1, n / 2);

        var order = Enumerable.Range(0, n).OrderBy(i => rs[i]).ToArray();
        double small = 0, big = 0;
        for (int k = 0; k < topK; k++)
        {
            int si = order[k];
            int bi = order[n - 1 - k];
            small += Math.Sqrt(xs[si] * xs[si] + ys[si] * ys[si]);
            big += Math.Sqrt(xs[bi] * xs[bi] + ys[bi] * ys[bi]);
        }
        return big / topK > small / topK;
    }

    /// <summary>最大互吞量（与 <c>LayoutSolver.MaxOverlap</c> 同一口径，这里方便链式调用）。</summary>
    public static double MaxOverlap(double[] xs, double[] ys, double[] rs)
        => LayoutSolver.MaxOverlap(xs, ys, rs);

    /// <summary>平均圆心距（调试/日志用）。</summary>
    public static double MeanDistance(double[] xs, double[] ys)
    {
        if (xs.Length == 0) return 0;
        double sum = 0;
        for (int i = 0; i < xs.Length; i++) sum += Math.Sqrt(xs[i] * xs[i] + ys[i] * ys[i]);
        return sum / xs.Length;
    }

    /// <summary>1-based 平均秩（并列取平均）。</summary>
    private static double[] Rank(double[] values)
    {
        int n = values.Length;
        int[] idx = Enumerable.Range(0, n).OrderBy(i => values[i]).ToArray();
        double[] rank = new double[n];

        int i2 = 0;
        while (i2 < n)
        {
            int j = i2;
            while (j + 1 < n && Math.Abs(values[idx[j + 1]] - values[idx[i2]]) < 1e-9) j++;
            double avg = (i2 + j) / 2.0 + 1;
            for (int k = i2; k <= j; k++) rank[idx[k]] = avg;
            i2 = j + 1;
        }
        return rank;
    }
}
