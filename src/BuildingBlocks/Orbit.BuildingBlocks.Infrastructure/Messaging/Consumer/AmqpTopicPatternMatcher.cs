namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;

/// <summary>
/// Exact AMQP 0-9-1 topic binding overlap detector (<c>*</c> = one dot-delimited word, <c>#</c> = zero or more words).
/// Used during startup registration validation to prevent overlapping queues on the same schema from silently
/// suppressing each other's deliveries via the schema-wide <c>inbox_messages (event_id)</c> primary key.
/// </summary>
internal static class AmqpTopicPatternMatcher
{
    public static bool PatternsOverlap(string patternA, string patternB)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(patternA);
        ArgumentException.ThrowIfNullOrWhiteSpace(patternB);

        string[] a = patternA.Trim().Split('.');
        string[] b = patternB.Trim().Split('.');

        int m = a.Length;
        int n = b.Length;
        bool[,] dp = new bool[m + 1, n + 1];
        dp[m, n] = true;

        for (int i = m; i >= 0; i--)
        {
            for (int j = n; j >= 0; j--)
            {
                if (i == m && j == n)
                {
                    continue;
                }

                bool overlap = false;

                if (i < m && a[i] == "#")
                {
                    // '#' matches zero words in B, or consumes one word/token in B.
                    overlap = dp[i + 1, j] || (j < n && dp[i, j + 1]);
                }

                if (!overlap && j < n && b[j] == "#")
                {
                    // '#' matches zero words in A, or consumes one word/token in A.
                    overlap = dp[i, j + 1] || (i < m && dp[i + 1, j]);
                }

                if (!overlap && i < m && j < n)
                {
                    bool tokenMatch = a[i] == "*"
                        || b[j] == "*"
                        || string.Equals(a[i], b[j], StringComparison.Ordinal);

                    if (tokenMatch)
                    {
                        overlap = dp[i + 1, j + 1];
                    }
                }

                dp[i, j] = overlap;
            }
        }

        return dp[0, 0];
    }
}
