namespace VSCSExtension.Core.AudioProcessing;

/// <summary>
/// Speeds speech up without changing its pitch (WSOLA: overlap-add of short windows, each one nudged to line up with
/// the waveform of the last so there is no warble), as it is read, so that a long recording is never held whole.
/// </summary>
sealed class TimeStretch
{
    const int Window = 960;          // 20 ms at 48 kHz
    const int Hop = Window / 2;      // output step, 50% overlap
    const int Search = 240;          // ±5 ms alignment search
    const int Stride = 2;            // correlation decimation, plenty for speech

    static readonly float[] Hann = MakeHann();

    readonly Func<float[], int, int, int> read;
    readonly int inputLength;
    readonly double analysisHop;

    // The input that the windows still to come can be taken from: from inputStart, inputCount samples long
    float[] input = new float[8192];
    int inputStart;
    int inputCount;

    // The output from the last window's start, a window long. Its first `ready` samples are final, and `taken` of those
    // have been read.
    readonly float[] output = new float[Window];
    int ready;
    int taken;
    int step;     // the last window added
    int prevSrc;  // where it came from
    bool ended;   // no more windows: the rest is what is in output, then silence

    static float[] MakeHann()
    {
        var w = new float[Window];
        for (int i = 0; i < Window; i++)
        {
            w[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Window));
        }

        return w;
    }

    /// <summary>Whether <paramref name="speed"/> changes audio <paramref name="inputLength"/> samples long at all.</summary>
    public static bool Changes(double speed, int inputLength) => speed > 1.001 && inputLength >= Window * 4;

    /// <param name="read">Reads the input in order, as <see cref="Read"/> does.</param>
    /// <param name="inputLength">How long the input is.</param>
    /// <param name="speed">How much faster it plays. See <see cref="Changes"/>.</param>
    public TimeStretch(Func<float[], int, int, int> read, int inputLength, double speed)
    {
        this.read = read;
        this.inputLength = inputLength;
        analysisHop = Hop * speed;
        Length = (int)(inputLength / speed);

        // Seed with the first window unchanged.
        Need(0, Window);
        for (int i = 0; i < Window; i++)
        {
            output[i] = input[i] * Hann[i];
        }

        ready = Hop;
    }

    /// <summary>How long it plays for, in samples.</summary>
    public int Length { get; }

    /// <summary>How far it has been read, in samples.</summary>
    public int Position { get; private set; }

    /// <summary>Reads the next samples, and returns how many: fewer than <paramref name="count"/> at its end.</summary>
    public int Read(float[] buffer, int offset, int count)
    {
        int done = 0;
        while (done < count && Position < Length)
        {
            if (taken == ready)
            {
                Advance();
            }

            int n = Math.Min(Math.Min(count - done, ready - taken), Length - Position);
            Array.Copy(output, taken, buffer, offset + done, n);
            taken += n;
            done += n;
            Position += n;
        }
        return done;
    }

    /// <summary>Clears the audio it holds.</summary>
    public void Wipe()
    {
        Array.Clear(input, 0, input.Length);
        Array.Clear(output, 0, output.Length);
        inputCount = 0;
        ended = true;
    }

    // Makes more of the output final
    void Advance()
    {
        // Move on past what has been read
        Array.Copy(output, ready, output, 0, Window - ready);
        Array.Clear(output, Window - ready, ready);
        taken = 0;

        if (!ended && AddWindow(step + 1))
        {
            step++;
            ready = Hop;
        }
        else
        {
            ended = true;
            ready = Window;
        }
    }

    // Adds window k, whose output starts at the start of output. False if there is none.
    bool AddWindow(int k)
    {
        int outPos = k * Hop;
        if (outPos > Length)
        {
            return false;
        }

        // The natural continuation of the last window is what we try to match.
        int natural = prevSrc + Hop;
        int nominal = (int)(k * analysisHop);
        int lo = Math.Max(0, nominal - Search);
        int hi = Math.Min(inputLength - Window, nominal + Search);
        if (lo > hi || natural + Hop > inputLength)
        {
            return false;
        }

        Need(Math.Min(natural, lo), Math.Max(natural + Hop, hi + Window));
        int best = Math.Max(lo, Math.Min(hi, nominal));
        double bestScore = double.NegativeInfinity;
        for (int cand = lo; cand <= hi; cand += Stride)
        {
            double score = 0;
            for (int i = 0; i < Hop; i += Stride)
            {
                score += In(natural + i) * In(cand + i);
            }

            if (score > bestScore) { bestScore = score; best = cand; }
        }

        for (int i = 0; i < Window; i++)
        {
            output[i] += In(best + i) * Hann[i];
        }

        prevSrc = best;
        return true;
    }

    float In(int i) => input[i - inputStart];

    // Holds the input from `from` (which never goes back) up to `to`. Input that can't be read is silence.
    void Need(int from, int to)
    {
        int drop = Math.Min(inputCount, from - inputStart);
        if (drop > 0)
        {
            Array.Copy(input, drop, input, 0, inputCount - drop);
            Array.Clear(input, inputCount - drop, drop);
            inputStart += drop;
            inputCount -= drop;
        }

        int more = to - (inputStart + inputCount);
        if (more <= 0)
        {
            return;
        }

        if (inputCount + more > input.Length)
        {
            Array.Resize(ref input, Math.Max(input.Length * 2, inputCount + more));
        }

        while (more > 0)
        {
            int n = read(input, inputCount, more);
            if (n <= 0)
            {
                break;
            }

            inputCount += n;
            more -= n;
        }

        // The input ended early (wiped): silence
        inputCount += more;
    }
}
