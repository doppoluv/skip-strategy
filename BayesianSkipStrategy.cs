using System.Numerics;

public sealed class BayesianSkipStrategy : ISkipStrategy
{
    private const int Subjects = 6;
    private const int Days = 100;
    private const int AllRules = (1 << 21) - 1;
    private const int Copies = (1 << Subjects) - 1;
    private static readonly int[] PredictsQuestion = BuildPredictions();

    private readonly int[] candidates = new int[Subjects];
    private readonly object historyLock = new();
    private IReadOnlyStudentHistory? previousHistory;
    private int firstHistoryDay = 1;
    private int daysSeen;
    private int yesterday;
    private int pastSkips;
    private double randomWeight;

    public string Name => "Цена прогула";

    public BayesianSkipStrategy() => Reset();

    private void Reset()
    {
        Array.Fill(candidates, AllRules);
        daysSeen = yesterday = pastSkips = 0;
        randomWeight = 30;
    }

    public bool[] DecideDay(int day, IReadOnlyStudentHistory history)
    {
        lock (historyLock)
        {
            if (day == 0)
            {
                firstHistoryDay = 0;
            }

            int semesterDay = day - firstHistoryDay + 1;
            ArgumentOutOfRangeException.ThrowIfLessThan(semesterDay, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(semesterDay, Days);

            return DecideFromHistory(semesterDay, history);
        }
    }

    private bool[] DecideFromHistory(int day, IReadOnlyStudentHistory history)
    {
        if (day == 1 || daysSeen > day - 1 || !ReferenceEquals(history, previousHistory))
        {
            Reset();
            previousHistory = history;
        }

        var attend = new bool[Subjects];
        Array.Fill(attend, true);

        while (daysSeen < day - 1)
        {
            if (!ReadCompletedDay(history))
            {
                return attend;
            }
        }

        int bank = Days + pastSkips;
        int remaining = Days - day;
        int predictions = PredictsQuestion[yesterday];
        Span<int> borderline = stackalloc int[Subjects];
        Span<double> risks = stackalloc double[Subjects];
        Span<double> losses = stackalloc double[Subjects];
        int count = 0;
        int certainSkips = 0;

        for (int s = 0; s < Subjects; s++)
        {
            int rules = candidates[s];
            if (rules == 0 || (rules & predictions) != 0)
            {
                continue;
            }

            double odds = 1 + 2 * Weight(rules) / randomWeight;
            if (odds <= bank)
            {
                continue;
            }

            double maxLoss = bank + 5 * remaining;
            if (odds > maxLoss + Subjects - 1)
            {
                attend[s] = false;
                certainSkips++;
                continue;
            }

            double loss = bank + ExpectedDeterministicPeers(s) * remaining / 2;

            if (odds > loss + Subjects - 1)
            {
                attend[s] = false;
                certainSkips++;
            }
            else if (odds > loss)
            {
                borderline[count] = s;
                risks[count] = 1 / (1 + odds);
                losses[count] = loss;
                count++;
            }
        }

        int best = 0;
        double bestGain = 0;
        for (int mask = 1; mask < 1 << count; mask++)
        {
            double risk = 0, sumRisk = 0, weightedLoss = 0;

            for (int bits = mask; bits != 0; bits &= bits - 1)
            {
                int i = BitOperations.TrailingZeroCount((uint)bits);
                risk += (1 - risk) * risks[i];
                sumRisk += risks[i];
                weightedLoss += risks[i] * losses[i];
            }

            double gain = BitOperations.PopCount((uint)mask) * (1 - risk) - risk * (certainSkips + weightedLoss / sumRisk);
            if (gain > bestGain)
            {
                bestGain = gain;
                best = mask;
            }
        }

        for (int i = 0; i < count; i++)
        {
            if ((best & (1 << i)) != 0)
            {
                attend[borderline[i]] = false;
            }
        }

        return attend;
    }

    private bool ReadCompletedDay(IReadOnlyStudentHistory history)
    {
        int asked = 0, skipped = 0;
        int historyDay = daysSeen + firstHistoryDay;

        for (int s = 0; s < Subjects; s++)
        {
            var subject = (Subject)s;
            if (!history.Attended(historyDay, subject))
            {
                skipped++;
                continue;
            }

            bool? answer = history.WasAsked(historyDay, subject);

            if (!answer.HasValue)
            {
                return false;
            }

            if (answer.Value)
            {
                asked |= 1 << s;
            }
        }

        int predictions = PredictsQuestion[yesterday];
        for (int s = 0; s < Subjects; s++)
        {
            candidates[s] &= (asked & (1 << s)) != 0 ? predictions : ~predictions;
        }

        yesterday = asked;
        randomWeight *= 0.5;
        pastSkips += skipped;
        daysSeen++;

        return true;
    }

    private double ExpectedDeterministicPeers(int subject)
    {
        double expected = 0;
        for (int s = 0; s < Subjects; s++)
        {
            int weight = Weight(candidates[s]);
            if (s != subject)
            {
                expected += weight / (weight + randomWeight);
            }
        }

        return expected;
    }

    private static int Weight(int rules) =>
        5 * BitOperations.PopCount((uint)(rules & Copies)) + 2 * BitOperations.PopCount((uint)(rules & ~Copies));

    private static int[] BuildPredictions()
    {
        var table = new int[1 << Subjects];
        for (int mask = 0; mask < table.Length; mask++)
        {
            int predictions = mask, rule = Subjects;
            for (int a = 0; a < Subjects; a++)
            {
                for (int b = a + 1; b < Subjects; b++, rule++)
                {
                    if ((((mask >> a) ^ (mask >> b)) & 1) != 0)
                    {
                        predictions |= 1 << rule;
                    }
                }
            }

            table[mask] = predictions;
        }

        return table;
    }
}
