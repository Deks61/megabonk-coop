using System;
using System.Collections.Generic;

namespace OmniBonk.Common.Audio8Bit
{
    public static class PolyphonicAudioAnalyzer
    {
        public const int AnalysisSampleRate = 22050;
        public const int FftSize = 2048;
        public const int HopSize = 512;

        private const int BassMinMidi = 28; // E1 ~41.2 Hz
        private const int BassMaxMidi = 56; // G#3 ~207.7 Hz
        private const int LeadMinMidi = 57; // A3 220.0 Hz
        private const int LeadMaxMidi = 104; // G#7 ~3322.4 Hz
        private const int MinNoteFrames = 2; // ~46.4 ms @ 22050 Hz / 512 hop
        private const double DrumRefractorySeconds = 0.090;

        private static readonly float[] HannWindow = BuildHannWindow(FftSize);
        private static readonly float HannNormalization = ComputeWindowNorm(HannWindow);
        private static readonly int[] BitReverseTable = BuildBitReverseTable(FftSize);
        private static readonly float[] CosTable;
        private static readonly float[] SinTable;

        static PolyphonicAudioAnalyzer()
        {
            BuildTwiddleTables(FftSize, out CosTable, out SinTable);
        }

        public static ChiptuneScore Analyze(AudioBuffer input)
        {
            if (input == null)
            {
                throw new ArgumentNullException(nameof(input));
            }

            AudioBuffer buffer = input.SampleRate == AnalysisSampleRate
                ? input
                : input.Resample(AnalysisSampleRate);

            var score = new ChiptuneScore
            {
                DurationSeconds = buffer.DurationSeconds
            };

            float[] samples = buffer.MonoSamples;
            if (samples.Length < 64)
            {
                return score;
            }

            int frameCount = samples.Length <= FftSize
                ? 1
                : 1 + ((samples.Length - FftSize) / HopSize);

            double hopSec = (double)HopSize / AnalysisSampleRate;
            float binHz = (float)AnalysisSampleRate / FftSize;
            int halfBins = FftSize / 2;

            var bassFrames = new int[frameCount];
            var bassVels = new float[frameCount];
            var pulse1Frames = new int[frameCount];
            var pulse1Vels = new float[frameCount];
            var pulse2Frames = new int[frameCount];
            var pulse2Vels = new float[frameCount];

            var lowFlux = new float[frameCount];
            var highFlux = new float[frameCount];
            var midHighRatio = new float[frameCount];

            var re = new float[FftSize];
            var im = new float[FftSize];
            var mag = new float[halfBins + 1];
            var prevMag = new float[halfBins + 1];

            int kickBinLo = Math.Max(1, (int)Math.Floor(45f / binHz));
            int kickBinHi = Math.Min(halfBins, (int)Math.Ceiling(140f / binHz));
            int snareMidLo = Math.Max(1, (int)Math.Floor(220f / binHz));
            int snareMidHi = Math.Min(halfBins, (int)Math.Ceiling(1400f / binHz));
            int highBinLo = Math.Max(1, (int)Math.Floor(1800f / binHz));
            int highBinHi = Math.Min(halfBins, (int)Math.Ceiling(9000f / binHz));

            // Track global peak magnitude for adaptive thresholding.
            float maxFramePeak = 0f;
            var allFrameBassSal = new float[frameCount];
            var allFrameLeadPeak = new float[frameCount];

            int prevP1 = -1;
            int prevP2 = -1;

            for (int f = 0; f < frameCount; f++)
            {
                int start = f * HopSize;
                for (int i = 0; i < FftSize; i++)
                {
                    int idx = start + i;
                    float s = idx < samples.Length ? samples[idx] : 0f;
                    re[i] = (float.IsFinite(s) ? s : 0f) * HannWindow[i];
                    im[i] = 0f;
                }

                ComputeRadix2Fft(re, im);

                float framePeak = 0f;
                for (int k = 0; k <= halfBins; k++)
                {
                    float m = MathF.Sqrt(re[k] * re[k] + im[k] * im[k]) * HannNormalization;
                    mag[k] = m;
                    if (m > framePeak)
                    {
                        framePeak = m;
                    }
                }

                if (framePeak > maxFramePeak)
                {
                    maxFramePeak = framePeak;
                }

                // 1) Bass channel detection (MIDI 28..56) using harmonic salience + fundamental check.
                DetectBassFrame(mag, binHz, out int bassMidi, out float bassSal, out float bassFundMag);
                bassFrames[f] = bassMidi;
                bassVels[f] = Math.Clamp(bassFundMag * 2.4f, 0.15f, 1.0f);
                allFrameBassSal[f] = bassSal;

                // 2) Lead + Harmony detection (MIDI 57..104) with harmonic salience, octave suppression, and voice leading.
                DetectLeadHarmonyFrame(
                    mag,
                    binHz,
                    prevP1,
                    prevP2,
                    out int p1Midi,
                    out float p1Mag,
                    out int p2Midi,
                    out float p2Mag);

                pulse1Frames[f] = p1Midi;
                pulse1Vels[f] = Math.Clamp(p1Mag * 2.2f, 0.15f, 1.0f);
                pulse2Frames[f] = p2Midi;
                pulse2Vels[f] = Math.Clamp(p2Mag * 2.2f, 0.15f, 1.0f);
                allFrameLeadPeak[f] = Math.Max(p1Mag, p2Mag);

                if (p1Midi >= 0) prevP1 = p1Midi;
                if (p2Midi >= 0) prevP2 = p2Midi;

                // 3) Drum spectral flux (two bands: Kick 45-140 Hz, Snare/HiHat 1800-9000 Hz).
                float lf = 0f;
                for (int k = kickBinLo; k <= kickBinHi; k++)
                {
                    float diff = mag[k] - prevMag[k];
                    if (diff > 0f) lf += diff;
                }

                float hf = 0f;
                float hEnergy = 0f;
                for (int k = highBinLo; k <= highBinHi; k++)
                {
                    float diff = mag[k] - prevMag[k];
                    if (diff > 0f) hf += diff;
                    hEnergy += mag[k];
                }

                float mEnergy = 0f;
                for (int k = snareMidLo; k <= snareMidHi; k++)
                {
                    mEnergy += mag[k];
                }

                lowFlux[f] = lf;
                highFlux[f] = hf;
                midHighRatio[f] = hEnergy > 1e-6f ? mEnergy / hEnergy : 0f;

                Array.Copy(mag, prevMag, halfBins + 1);
            }

            // Apply adaptive global floor so silence / tiny noise doesn't produce phantom notes.
            float bassFloor = Math.Max(0.015f, maxFramePeak * 0.08f);
            float leadFloor = Math.Max(0.015f, maxFramePeak * 0.07f);

            for (int f = 0; f < frameCount; f++)
            {
                if (allFrameBassSal[f] < bassFloor)
                {
                    bassFrames[f] = -1;
                }

                if (allFrameLeadPeak[f] < leadFloor)
                {
                    pulse1Frames[f] = -1;
                    pulse2Frames[f] = -1;
                }
            }

            // 3-frame median filter on bass pitch sequence for rock-solid low end.
            int[] smoothedBass = ApplyMedianFilter3(bassFrames);

            ExtractNoteEvents(smoothedBass, bassVels, hopSec, MinNoteFrames, score.TriangleBass);
            ExtractNoteEvents(pulse1Frames, pulse1Vels, hopSec, MinNoteFrames, score.Pulse1);
            ExtractNoteEvents(pulse2Frames, pulse2Vels, hopSec, MinNoteFrames, score.Pulse2);

            DetectDrumOnsets(lowFlux, highFlux, midHighRatio, hopSec, score.Drums);
            return score;
        }

        private static void DetectBassFrame(
            float[] mag,
            float binHz,
            out int bestMidi,
            out float bestSalience,
            out float bestFundMag)
        {
            bestMidi = -1;
            bestSalience = 0f;
            bestFundMag = 0f;

            // Evaluate local spectral peaks first for sub-bin accuracy on low frequencies.
            float maxBassMag = 0f;
            int minBin = Math.Max(1, (int)Math.Floor(MidiToFrequency(BassMinMidi - 1) / binHz));
            int maxBin = Math.Min(mag.Length - 2, (int)Math.Ceiling(MidiToFrequency(BassMaxMidi + 1) / binHz));
            for (int k = minBin; k <= maxBin; k++)
            {
                if (mag[k] > maxBassMag) maxBassMag = mag[k];
            }

            if (maxBassMag < 0.012f)
            {
                return;
            }

            // Refine candidate MIDI notes from local peaks inside the bass range.
            var peakCandidates = new List<(int Midi, float FundMag)>();
            for (int k = minBin; k <= maxBin; k++)
            {
                float cur = mag[k];
                if (cur < maxBassMag * 0.25f)
                {
                    continue;
                }

                if (cur >= mag[k - 1] && cur >= mag[k + 1])
                {
                    float freq = RefinePeakFrequency(mag, k, binHz);
                    int midi = (int)Math.Round(FrequencyToMidi(freq));
                    if (midi >= BassMinMidi && midi <= BassMaxMidi)
                    {
                        peakCandidates.Add((midi, cur));
                    }
                }
            }

            for (int i = 0; i < peakCandidates.Count; i++)
            {
                int midi = peakCandidates[i].Midi;
                float f0 = MidiToFrequency(midi);
                float m1 = Math.Max(SampleMagnitude(mag, f0 / binHz), peakCandidates[i].FundMag);
                float m2 = SampleMagnitude(mag, (2f * f0) / binHz);
                float m3 = SampleMagnitude(mag, (3f * f0) / binHz);

                // Additive harmonic reinforcement works for BOTH pure sines and harmonic-rich basses
                // (unlike pure multiplicative HPS which zeros out pure sine waves).
                float salience = m1 + (0.35f * m2) + (0.15f * m3);
                if (salience > bestSalience)
                {
                    bestSalience = salience;
                    bestMidi = midi;
                    bestFundMag = m1;
                }
            }

            // Fallback: check grid if no crisp local peak was separated (e.g., low-end smear).
            if (bestMidi < 0)
            {
                for (int midi = BassMinMidi; midi <= BassMaxMidi; midi++)
                {
                    float f0 = MidiToFrequency(midi);
                    float m1 = SampleMagnitude(mag, f0 / binHz);
                    if (m1 < maxBassMag * 0.45f) continue;
                    float m2 = SampleMagnitude(mag, (2f * f0) / binHz);
                    float salience = m1 + (0.30f * m2);
                    if (salience > bestSalience)
                    {
                        bestSalience = salience;
                        bestMidi = midi;
                        bestFundMag = m1;
                    }
                }
            }
        }

        private static void DetectLeadHarmonyFrame(
            float[] mag,
            float binHz,
            int prevP1,
            int prevP2,
            out int p1Midi,
            out float p1Mag,
            out int p2Midi,
            out float p2Mag)
        {
            p1Midi = -1;
            p1Mag = 0f;
            p2Midi = -1;
            p2Mag = 0f;

            int minBin = Math.Max(1, (int)Math.Floor(MidiToFrequency(LeadMinMidi - 1) / binHz));
            int maxBin = Math.Min(mag.Length - 2, (int)Math.Ceiling(MidiToFrequency(LeadMaxMidi + 1) / binHz));

            float maxLeadMag = 0f;
            for (int k = minBin; k <= maxBin; k++)
            {
                if (mag[k] > maxLeadMag) maxLeadMag = mag[k];
            }

            if (maxLeadMag < 0.012f)
            {
                return;
            }

            // Collect peak-refined candidates in the lead/harmony band.
            const int noteCount = LeadMaxMidi - LeadMinMidi + 1;
            Span<float> salience = stackalloc float[noteCount];
            Span<float> fundMag = stackalloc float[noteCount];

            for (int k = minBin; k <= maxBin; k++)
            {
                float cur = mag[k];
                if (cur < maxLeadMag * 0.18f)
                {
                    continue;
                }

                if (cur >= mag[k - 1] && cur >= mag[k + 1])
                {
                    float freq = RefinePeakFrequency(mag, k, binHz);
                    int midi = (int)Math.Round(FrequencyToMidi(freq));
                    if (midi < LeadMinMidi || midi > LeadMaxMidi)
                    {
                        continue;
                    }

                    int idx = midi - LeadMinMidi;
                    float f0 = MidiToFrequency(midi);
                    float m1 = Math.Max(cur, SampleMagnitude(mag, f0 / binHz));
                    float m2 = SampleMagnitude(mag, (2f * f0) / binHz);
                    float m3 = SampleMagnitude(mag, (3f * f0) / binHz);
                    float m4 = SampleMagnitude(mag, (4f * f0) / binHz);

                    float sal = m1 + (0.40f * m2) + (0.20f * m3) + (0.10f * m4);
                    if (sal > salience[idx])
                    {
                        salience[idx] = sal;
                        fundMag[idx] = m1;
                    }
                }
            }

            // Pick primary peak.
            int firstIdx = -1;
            float firstSal = 0f;
            for (int i = 0; i < noteCount; i++)
            {
                if (salience[i] > firstSal)
                {
                    firstSal = salience[i];
                    firstIdx = i;
                }
            }

            if (firstIdx < 0 || fundMag[firstIdx] < 0.012f)
            {
                return;
            }

            int noteA = LeadMinMidi + firstIdx;
            float magA = fundMag[firstIdx];

            // Pick secondary peak with neighbor (±2 semitones) and octave (±12, ±24) suppression.
            int secondIdx = -1;
            float secondSal = 0f;
            float secondThreshold = Math.Max(0.012f, firstSal * 0.28f);
            float secondMagThreshold = Math.Max(0.012f, magA * 0.26f);

            for (int i = 0; i < noteCount; i++)
            {
                int midi = LeadMinMidi + i;
                int dist = Math.Abs(midi - noteA);
                if (dist <= 2 || dist == 12 || dist == 24)
                {
                    continue;
                }

                if (salience[i] >= secondThreshold && fundMag[i] >= secondMagThreshold && salience[i] > secondSal)
                {
                    secondSal = salience[i];
                    secondIdx = i;
                }
            }

            if (secondIdx < 0)
            {
                // Single active voice: assign to Pulse1.
                p1Midi = noteA;
                p1Mag = magA;
                return;
            }

            int noteB = LeadMinMidi + secondIdx;
            float magB = fundMag[secondIdx];

            // Voice leading: keep smooth continuity when previous dual voices exist.
            if (prevP1 >= 0 && prevP2 >= 0)
            {
                int costDirect = Math.Abs(noteA - prevP1) + Math.Abs(noteB - prevP2);
                int costSwapped = Math.Abs(noteB - prevP1) + Math.Abs(noteA - prevP2);
                if (costDirect <= costSwapped)
                {
                    p1Midi = noteA;
                    p1Mag = magA;
                    p2Midi = noteB;
                    p2Mag = magB;
                }
                else
                {
                    p1Midi = noteB;
                    p1Mag = magB;
                    p2Midi = noteA;
                    p2Mag = magA;
                }
            }
            else
            {
                // Default: higher pitch to Pulse1 (lead), lower pitch to Pulse2 (harmony).
                if (noteA >= noteB)
                {
                    p1Midi = noteA;
                    p1Mag = magA;
                    p2Midi = noteB;
                    p2Mag = magB;
                }
                else
                {
                    p1Midi = noteB;
                    p1Mag = magB;
                    p2Midi = noteA;
                    p2Mag = magA;
                }
            }
        }

        private static void DetectDrumOnsets(
            float[] lowFlux,
            float[] highFlux,
            float[] midHighRatio,
            double hopSec,
            List<ChiptuneDrumEvent> drums)
        {
            int n = lowFlux.Length;
            if (n < 3)
            {
                return;
            }

            float maxLow = 0f;
            float maxHigh = 0f;
            for (int i = 0; i < n; i++)
            {
                if (lowFlux[i] > maxLow) maxLow = lowFlux[i];
                if (highFlux[i] > maxHigh) maxHigh = highFlux[i];
            }

            const int windowHalf = 11; // ~0.51 s adaptive neighborhood
            double lastKickTime = -10.0;
            double lastHighTime = -10.0;

            float kickAbsFloor = Math.Max(0.18f, maxLow * 0.28f);
            float highAbsFloor = Math.Max(0.35f, maxHigh * 0.28f);

            for (int f = 1; f < n - 1; f++)
            {
                double timeSec = f * hopSec;
                int wStart = Math.Max(0, f - windowHalf);
                int wEnd = Math.Min(n - 1, f + windowHalf);
                int count = wEnd - wStart + 1;

                // Kick band onset (45-140 Hz)
                float lf = lowFlux[f];
                if (lf >= lowFlux[f - 1] && lf > lowFlux[f + 1] && lf >= kickAbsFloor && (timeSec - lastKickTime) >= DrumRefractorySeconds)
                {
                    float sumLow = 0f;
                    for (int j = wStart; j <= wEnd; j++) sumLow += lowFlux[j];
                    float localMean = sumLow / count;
                    if (lf > localMean * 1.9f)
                    {
                        float vel = Math.Clamp(lf / Math.Max(0.01f, maxLow), 0.35f, 1.0f);
                        drums.Add(new ChiptuneDrumEvent(timeSec, ChiptuneDrumKind.Kick, vel));
                        lastKickTime = timeSec;
                    }
                }

                // Snare / HiHat band onset (1800-9000 Hz)
                float hf = highFlux[f];
                if (hf >= highFlux[f - 1] && hf > highFlux[f + 1] && hf >= highAbsFloor && (timeSec - lastHighTime) >= DrumRefractorySeconds)
                {
                    float sumHigh = 0f;
                    for (int j = wStart; j <= wEnd; j++) sumHigh += highFlux[j];
                    float localMean = sumHigh / count;
                    if (hf > localMean * 1.9f)
                    {
                        ChiptuneDrumKind kind = midHighRatio[f] > 0.35f ? ChiptuneDrumKind.Snare : ChiptuneDrumKind.HiHat;
                        float vel = Math.Clamp(hf / Math.Max(0.01f, maxHigh), 0.30f, 1.0f);
                        drums.Add(new ChiptuneDrumEvent(timeSec, kind, vel));
                        lastHighTime = timeSec;
                    }
                }
            }
        }

        private static int[] ApplyMedianFilter3(int[] notes)
        {
            var result = new int[notes.Length];
            if (notes.Length < 3)
            {
                Array.Copy(notes, result, notes.Length);
                return result;
            }

            result[0] = notes[0];
            result[notes.Length - 1] = notes[notes.Length - 1];

            for (int i = 1; i < notes.Length - 1; i++)
            {
                int a = notes[i - 1];
                int b = notes[i];
                int c = notes[i + 1];

                // If at least two neighbors are silent, treat as silence to suppress single-frame glitches.
                int silentCount = (a < 0 ? 1 : 0) + (b < 0 ? 1 : 0) + (c < 0 ? 1 : 0);
                if (silentCount >= 2)
                {
                    result[i] = -1;
                    continue;
                }

                // If exactly one is silent, keep the middle if active, else consensus of neighbors.
                if (a < 0) result[i] = b;
                else if (b < 0) result[i] = a == c ? a : -1;
                else if (c < 0) result[i] = b;
                else result[i] = Median3(a, b, c);
            }

            return result;
        }

        private static int Median3(int a, int b, int c)
        {
            if (a > b) (a, b) = (b, a);
            if (b > c) (b, c) = (c, b);
            if (a > b) (a, b) = (b, a);
            return b;
        }

        private static void ExtractNoteEvents(
            int[] midiFrames,
            float[] velocities,
            double hopSec,
            int minFrames,
            List<ChiptuneNoteEvent> output)
        {
            int curMidi = -1;
            int startFrame = 0;
            float velSum = 0f;
            int velCount = 0;

            void Flush(int endFrame)
            {
                if (curMidi >= 0 && (endFrame - startFrame) >= minFrames)
                {
                    double startSec = startFrame * hopSec;
                    double durSec = (endFrame - startFrame) * hopSec;
                    float avgVel = velCount > 0 ? Math.Clamp(velSum / velCount, 0.15f, 1.0f) : 0.7f;
                    output.Add(new ChiptuneNoteEvent(startSec, durSec, curMidi, avgVel));
                }

                curMidi = -1;
                velSum = 0f;
                velCount = 0;
            }

            for (int f = 0; f < midiFrames.Length; f++)
            {
                int midi = midiFrames[f];
                if (midi != curMidi)
                {
                    Flush(f);
                    if (midi >= 0)
                    {
                        curMidi = midi;
                        startFrame = f;
                        velSum = velocities[f];
                        velCount = 1;
                    }
                }
                else if (midi >= 0)
                {
                    velSum += velocities[f];
                    velCount++;
                }
            }

            Flush(midiFrames.Length);
        }

        private static float RefinePeakFrequency(float[] mag, int bin, float binHz)
        {
            if (bin <= 0 || bin >= mag.Length - 1)
            {
                return bin * binHz;
            }

            float alpha = MathF.Log(Math.Max(1e-9f, mag[bin - 1]));
            float beta = MathF.Log(Math.Max(1e-9f, mag[bin]));
            float gamma = MathF.Log(Math.Max(1e-9f, mag[bin + 1]));
            float denom = alpha - (2f * beta) + gamma;
            float delta = MathF.Abs(denom) > 1e-7f ? 0.5f * (alpha - gamma) / denom : 0f;
            delta = Math.Clamp(delta, -0.5f, 0.5f);
            return (bin + delta) * binHz;
        }

        private static float SampleMagnitude(float[] mag, float binPos)
        {
            if (binPos < 0f || binPos >= mag.Length - 1)
            {
                return 0f;
            }

            int i0 = (int)binPos;
            float frac = binPos - i0;
            return mag[i0] + (mag[i0 + 1] - mag[i0]) * frac;
        }

        private static float MidiToFrequency(int midi)
        {
            return 440f * MathF.Pow(2f, (midi - 69) / 12f);
        }

        private static float FrequencyToMidi(float freq)
        {
            return 69f + (12f * MathF.Log2(Math.Max(1f, freq) / 440f));
        }

        private static void ComputeRadix2Fft(float[] re, float[] im)
        {
            int n = re.Length;
            for (int i = 0; i < n; i++)
            {
                int j = BitReverseTable[i];
                if (j > i)
                {
                    (re[i], re[j]) = (re[j], re[i]);
                    (im[i], im[j]) = (im[j], im[i]);
                }
            }

            for (int size = 2; size <= n; size <<= 1)
            {
                int half = size >> 1;
                int step = n / size;
                for (int i = 0; i < n; i += size)
                {
                    int twiddleIdx = 0;
                    for (int k = 0; k < half; k++)
                    {
                        float wr = CosTable[twiddleIdx];
                        float wi = SinTable[twiddleIdx];
                        int even = i + k;
                        int odd = even + half;

                        float tr = (wr * re[odd]) - (wi * im[odd]);
                        float ti = (wr * im[odd]) + (wi * re[odd]);

                        re[odd] = re[even] - tr;
                        im[odd] = im[even] - ti;
                        re[even] += tr;
                        im[even] += ti;

                        twiddleIdx += step;
                    }
                }
            }
        }

        private static float[] BuildHannWindow(int size)
        {
            var w = new float[size];
            double denom = size - 1;
            for (int i = 0; i < size; i++)
            {
                w[i] = (float)(0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / denom)));
            }

            return w;
        }

        private static float ComputeWindowNorm(float[] window)
        {
            double sum = 0.0;
            for (int i = 0; i < window.Length; i++)
            {
                sum += window[i];
            }

            return sum > 0.0 ? (float)(2.0 / sum) : 1.0f;
        }

        private static int[] BuildBitReverseTable(int size)
        {
            var table = new int[size];
            int bits = (int)Math.Log2(size);
            for (int i = 0; i < size; i++)
            {
                int x = i;
                int rev = 0;
                for (int b = 0; b < bits; b++)
                {
                    rev = (rev << 1) | (x & 1);
                    x >>= 1;
                }

                table[i] = rev;
            }

            return table;
        }

        private static void BuildTwiddleTables(int size, out float[] cos, out float[] sin)
        {
            int half = size / 2;
            cos = new float[half];
            sin = new float[half];
            for (int i = 0; i < half; i++)
            {
                double angle = -2.0 * Math.PI * i / size;
                cos[i] = (float)Math.Cos(angle);
                sin[i] = (float)Math.Sin(angle);
            }
        }
    }
}
