using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OmniBonk.Common.Audio8Bit
{
    public static class MidiFileParser
    {
        private const int PercussionChannel = 9; // GM channel 10 (0-based index 9)
        private const int BassMaxMidiNoteExclusive = 55;
        private const int DefaultMicrosecondsPerQuarterNote = 500000; // 120 BPM
        private const double MinNoteDurationSeconds = 0.02;

        private readonly struct RawTempoEvent
        {
            public RawTempoEvent(long tick, int microsecondsPerQuarterNote)
            {
                Tick = tick;
                MicrosecondsPerQuarterNote = microsecondsPerQuarterNote;
            }

            public long Tick { get; }

            public int MicrosecondsPerQuarterNote { get; }
        }

        private readonly struct TempoSegment
        {
            public TempoSegment(long startTick, double startSeconds, int microsecondsPerQuarterNote)
            {
                StartTick = startTick;
                StartSeconds = startSeconds;
                MicrosecondsPerQuarterNote = microsecondsPerQuarterNote;
            }

            public long StartTick { get; }

            public double StartSeconds { get; }

            public int MicrosecondsPerQuarterNote { get; }
        }

        private readonly struct RawNoteEvent
        {
            public RawNoteEvent(long startTick, long endTick, int channel, int midiNote, int velocity)
            {
                StartTick = startTick;
                EndTick = endTick;
                Channel = channel;
                MidiNote = midiNote;
                Velocity = velocity;
            }

            public long StartTick { get; }

            public long EndTick { get; }

            public int Channel { get; }

            public int MidiNote { get; }

            public int Velocity { get; }
        }

        private readonly struct TimedNote
        {
            public TimedNote(double startSec, double endSec, int midiNote, float velocity)
            {
                StartSec = startSec;
                EndSec = endSec;
                MidiNote = midiNote;
                Velocity = velocity;
            }

            public double StartSec { get; }

            public double EndSec { get; }

            public int MidiNote { get; }

            public float Velocity { get; }
        }

        public static ChiptuneScore ParseFile(string midiPath)
        {
            if (string.IsNullOrWhiteSpace(midiPath))
            {
                throw new ArgumentException("MIDI file path cannot be null or whitespace.", nameof(midiPath));
            }

            byte[] data = File.ReadAllBytes(midiPath);
            return Parse(data);
        }

        public static ChiptuneScore Parse(byte[] data)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            return Parse(data.AsSpan());
        }

        public static ChiptuneScore Parse(ReadOnlySpan<byte> data)
        {
            if (data.Length < 14)
            {
                throw new InvalidDataException("MIDI data is too short to contain a valid MThd header.");
            }

            if (data[0] != (byte)'M' || data[1] != (byte)'T' || data[2] != (byte)'h' || data[3] != (byte)'d')
            {
                throw new InvalidDataException("Missing MThd signature in MIDI data.");
            }

            uint headerLength = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(4, 4));
            if (headerLength < 6 || 8 + headerLength > data.Length)
            {
                throw new InvalidDataException($"Invalid MIDI header length: {headerLength}.");
            }

            ushort format = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(8, 2));
            ushort trackCount = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(10, 2));
            ushort rawDivision = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(12, 2));

            if (format > 2)
            {
                throw new NotSupportedException($"Unsupported MIDI format: {format}.");
            }

            if (rawDivision == 0)
            {
                throw new InvalidDataException("MIDI time division cannot be zero.");
            }

            bool isSmpte = (rawDivision & 0x8000) != 0;
            int ticksPerQuarterNote = isSmpte ? 0 : rawDivision;
            double smpteTicksPerSecond = 0.0;
            if (isSmpte)
            {
                int negFps = (sbyte)(rawDivision >> 8);
                int fps = Math.Abs(negFps);
                if (fps == 29)
                {
                    smpteTicksPerSecond = 29.97 * (rawDivision & 0xFF);
                }
                else
                {
                    smpteTicksPerSecond = Math.Max(1, fps) * Math.Max(1, rawDivision & 0xFF);
                }
            }

            var tempoEvents = new List<RawTempoEvent>();
            var rawNotes = new List<RawNoteEvent>();
            long maxTick = 0;

            int offset = 8 + (int)headerLength;
            int tracksParsed = 0;
            while (offset + 8 <= data.Length && tracksParsed < trackCount)
            {
                bool isMTrk = data[offset] == (byte)'M' &&
                              data[offset + 1] == (byte)'T' &&
                              data[offset + 2] == (byte)'r' &&
                              data[offset + 3] == (byte)'k';
                uint chunkLength = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset + 4, 4));
                offset += 8;

                if (chunkLength > (uint)(data.Length - offset))
                {
                    throw new InvalidDataException($"MIDI track chunk extends past end of file ({chunkLength} bytes).");
                }

                if (isMTrk)
                {
                    ParseTrackChunk(data.Slice(offset, (int)chunkLength), tempoEvents, rawNotes, ref maxTick);
                    tracksParsed++;
                }

                offset += (int)chunkLength;
            }

            var tempoSegments = isSmpte
                ? new List<TempoSegment>()
                : BuildTempoMap(tempoEvents, ticksPerQuarterNote);

            double TicksToSeconds(long tick)
            {
                if (isSmpte)
                {
                    return tick / smpteTicksPerSecond;
                }

                return ConvertTicksToSeconds(tick, tempoSegments, ticksPerQuarterNote);
            }

            var score = new ChiptuneScore();
            var bassCandidates = new List<TimedNote>();
            var melodyCandidates = new List<TimedNote>();

            foreach (var note in rawNotes)
            {
                double startSec = TicksToSeconds(note.StartTick);
                double endSec = TicksToSeconds(note.EndTick);
                if (endSec - startSec < MinNoteDurationSeconds)
                {
                    endSec = startSec + MinNoteDurationSeconds;
                }

                float velocity = Math.Clamp(note.Velocity / 127f, 0.08f, 1.0f);
                if (note.Channel == PercussionChannel)
                {
                    score.Drums.Add(new ChiptuneDrumEvent(startSec, MapPercussionKind(note.MidiNote), velocity));
                }
                else if (note.MidiNote < BassMaxMidiNoteExclusive)
                {
                    bassCandidates.Add(new TimedNote(startSec, endSec, Math.Clamp(note.MidiNote, 24, 108), velocity));
                }
                else
                {
                    melodyCandidates.Add(new TimedNote(startSec, endSec, Math.Clamp(note.MidiNote, 24, 108), velocity));
                }
            }

            AllocateBassVoice(bassCandidates, score.TriangleBass);
            AllocateDualPulseVoices(melodyCandidates, score.Pulse1, score.Pulse2);
            score.Drums.Sort((a, b) => a.TimeSec != b.TimeSec ? a.TimeSec.CompareTo(b.TimeSec) : a.Kind.CompareTo(b.Kind));

            double duration = TicksToSeconds(maxTick);
            foreach (var n in score.Pulse1)
            {
                if (n.EndSec > duration) duration = n.EndSec;
            }

            foreach (var n in score.Pulse2)
            {
                if (n.EndSec > duration) duration = n.EndSec;
            }

            foreach (var n in score.TriangleBass)
            {
                if (n.EndSec > duration) duration = n.EndSec;
            }

            foreach (var d in score.Drums)
            {
                double drumEnd = d.TimeSec + 0.12;
                if (drumEnd > duration) duration = drumEnd;
            }

            score.DurationSeconds = duration;
            return score;
        }

        private static void ParseTrackChunk(
            ReadOnlySpan<byte> trackData,
            List<RawTempoEvent> tempoEvents,
            List<RawNoteEvent> rawNotes,
            ref long maxTick)
        {
            int pos = 0;
            long tick = 0;
            byte runningStatus = 0;
            var activeNotes = new Dictionary<(int Channel, int Note), Stack<(long StartTick, int Velocity)>>();

            while (pos < trackData.Length)
            {
                long delta = ReadVlq(trackData, ref pos);
                tick += delta;
                if (tick > maxTick)
                {
                    maxTick = tick;
                }

                if (pos >= trackData.Length)
                {
                    break;
                }

                byte status = trackData[pos];
                if (status < 0x80)
                {
                    if (runningStatus == 0)
                    {
                        throw new InvalidDataException($"Encountered MIDI data byte without running status at track offset {pos}.");
                    }

                    status = runningStatus;
                }
                else
                {
                    pos++;
                    if (status < 0xF0)
                    {
                        runningStatus = status;
                    }
                    else
                    {
                        runningStatus = 0;
                    }
                }

                if (status == 0xFF)
                {
                    if (pos >= trackData.Length)
                    {
                        break;
                    }

                    byte metaType = trackData[pos++];
                    int metaLen = (int)Math.Min(ReadVlq(trackData, ref pos), trackData.Length - pos);
                    if (metaType == 0x51 && metaLen == 3)
                    {
                        int usPerQuarter = (trackData[pos] << 16) | (trackData[pos + 1] << 8) | trackData[pos + 2];
                        if (usPerQuarter > 0)
                        {
                            tempoEvents.Add(new RawTempoEvent(tick, usPerQuarter));
                        }
                    }

                    pos += metaLen;
                    if (metaType == 0x2F)
                    {
                        break;
                    }

                    continue;
                }

                if (status == 0xF0 || status == 0xF7)
                {
                    int sysexLen = (int)Math.Min(ReadVlq(trackData, ref pos), trackData.Length - pos);
                    pos += sysexLen;
                    continue;
                }

                if (status >= 0xF1)
                {
                    // Rare system common/realtime bytes inside SMF streams.
                    int skip = status switch
                    {
                        0xF1 => 1,
                        0xF2 => 2,
                        0xF3 => 1,
                        _ => 0
                    };
                    pos = Math.Min(trackData.Length, pos + skip);
                    continue;
                }

                int command = status & 0xF0;
                int channel = status & 0x0F;

                switch (command)
                {
                    case 0x80: // Note Off
                    {
                        if (pos + 2 > trackData.Length) return;
                        int note = trackData[pos++] & 0x7F;
                        pos++; // release velocity
                        CloseActiveNote(activeNotes, channel, note, tick, rawNotes);
                        break;
                    }
                    case 0x90: // Note On
                    {
                        if (pos + 2 > trackData.Length) return;
                        int note = trackData[pos++] & 0x7F;
                        int velocity = trackData[pos++] & 0x7F;
                        if (velocity == 0)
                        {
                            CloseActiveNote(activeNotes, channel, note, tick, rawNotes);
                        }
                        else
                        {
                            var key = (channel, note);
                            if (!activeNotes.TryGetValue(key, out var stack))
                            {
                                stack = new Stack<(long, int)>();
                                activeNotes[key] = stack;
                            }

                            stack.Push((tick, velocity));
                        }

                        break;
                    }
                    case 0xA0: // Polyphonic key pressure
                    case 0xB0: // Control change
                    case 0xE0: // Pitch bend
                        pos = Math.Min(trackData.Length, pos + 2);
                        break;
                    case 0xC0: // Program change
                    case 0xD0: // Channel aftertouch
                        pos = Math.Min(trackData.Length, pos + 1);
                        break;
                }
            }

            // Close any dangling notes at end of track.
            foreach (var kvp in activeNotes)
            {
                while (kvp.Value.Count > 0)
                {
                    var (startTick, velocity) = kvp.Value.Pop();
                    rawNotes.Add(new RawNoteEvent(startTick, Math.Max(startTick + 1, tick), kvp.Key.Channel, kvp.Key.Note, velocity));
                }
            }
        }

        private static void CloseActiveNote(
            Dictionary<(int Channel, int Note), Stack<(long StartTick, int Velocity)>> activeNotes,
            int channel,
            int note,
            long endTick,
            List<RawNoteEvent> rawNotes)
        {
            var key = (channel, note);
            if (!activeNotes.TryGetValue(key, out var stack) || stack.Count == 0)
            {
                return;
            }

            var (startTick, velocity) = stack.Pop();
            if (endTick > startTick)
            {
                rawNotes.Add(new RawNoteEvent(startTick, endTick, channel, note, velocity));
            }
        }

        private static long ReadVlq(ReadOnlySpan<byte> data, ref int pos)
        {
            long value = 0;
            int bytesRead = 0;
            while (pos < data.Length)
            {
                byte b = data[pos++];
                value = (value << 7) | (uint)(b & 0x7F);
                bytesRead++;
                if ((b & 0x80) == 0)
                {
                    return value;
                }

                if (bytesRead >= 8)
                {
                    throw new InvalidDataException("MIDI variable-length quantity exceeds 8 bytes.");
                }
            }

            return value;
        }

        private static List<TempoSegment> BuildTempoMap(List<RawTempoEvent> rawEvents, int ticksPerQuarterNote)
        {
            var segments = new List<TempoSegment>();
            var ordered = rawEvents
                .OrderBy(e => e.Tick)
                .ToList();

            long curTick = 0;
            double curSec = 0.0;
            int curTempo = DefaultMicrosecondsPerQuarterNote;
            segments.Add(new TempoSegment(curTick, curSec, curTempo));

            foreach (var ev in ordered)
            {
                if (ev.Tick == curTick)
                {
                    curTempo = ev.MicrosecondsPerQuarterNote;
                    segments[segments.Count - 1] = new TempoSegment(curTick, curSec, curTempo);
                    continue;
                }

                double deltaSec = (double)(ev.Tick - curTick) * curTempo / (ticksPerQuarterNote * 1_000_000.0);
                curSec += deltaSec;
                curTick = ev.Tick;
                curTempo = ev.MicrosecondsPerQuarterNote;
                segments.Add(new TempoSegment(curTick, curSec, curTempo));
            }

            return segments;
        }

        private static double ConvertTicksToSeconds(long tick, List<TempoSegment> segments, int ticksPerQuarterNote)
        {
            if (tick <= 0 || segments.Count == 0)
            {
                return 0.0;
            }

            int lo = 0;
            int hi = segments.Count - 1;
            int best = 0;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) / 2);
                if (segments[mid].StartTick <= tick)
                {
                    best = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            var seg = segments[best];
            return seg.StartSeconds + (double)(tick - seg.StartTick) * seg.MicrosecondsPerQuarterNote / (ticksPerQuarterNote * 1_000_000.0);
        }

        private static ChiptuneDrumKind MapPercussionKind(int midiNote)
        {
            return midiNote switch
            {
                35 or 36 or 41 or 43 => ChiptuneDrumKind.Kick,
                37 or 38 or 39 or 40 or 45 or 47 or 48 or 50 => ChiptuneDrumKind.Snare,
                _ => ChiptuneDrumKind.HiHat
            };
        }

        private static void AllocateBassVoice(List<TimedNote> candidates, List<ChiptuneNoteEvent> output)
        {
            if (candidates.Count == 0)
            {
                return;
            }

            // Sort by start time, preferring lowest note when simultaneous.
            var sorted = candidates
                .OrderBy(n => n.StartSec)
                .ThenBy(n => n.MidiNote)
                .ToList();

            foreach (var note in sorted)
            {
                if (output.Count == 0)
                {
                    output.Add(new ChiptuneNoteEvent(note.StartSec, note.EndSec - note.StartSec, note.MidiNote, note.Velocity));
                    continue;
                }

                var prev = output[output.Count - 1];
                if (note.StartSec < prev.EndSec - 0.002)
                {
                    if (Math.Abs(note.StartSec - prev.StartSec) < 0.015)
                    {
                        // Simultaneous chord in bass register: keep the lowest fundamental note.
                        if (note.MidiNote < prev.MidiNote)
                        {
                            output[output.Count - 1] = new ChiptuneNoteEvent(note.StartSec, Math.Max(prev.EndSec, note.EndSec) - note.StartSec, note.MidiNote, Math.Max(prev.Velocity, note.Velocity));
                        }
                        continue;
                    }

                    // Trim previous note cleanly where the new bass note begins.
                    double trimmedDur = note.StartSec - prev.StartSec;
                    if (trimmedDur >= 0.015)
                    {
                        output[output.Count - 1] = new ChiptuneNoteEvent(prev.StartSec, trimmedDur, prev.MidiNote, prev.Velocity);
                    }
                    else
                    {
                        output.RemoveAt(output.Count - 1);
                    }
                }

                output.Add(new ChiptuneNoteEvent(note.StartSec, note.EndSec - note.StartSec, note.MidiNote, note.Velocity));
            }
        }

        private static void AllocateDualPulseVoices(
            List<TimedNote> candidates,
            List<ChiptuneNoteEvent> pulse1,
            List<ChiptuneNoteEvent> pulse2)
        {
            if (candidates.Count == 0)
            {
                return;
            }

            // Sweep-line event points: assign highest active note to Pulse1, second highest to Pulse2.
            var timePoints = new SortedSet<double>();
            foreach (var n in candidates)
            {
                timePoints.Add(n.StartSec);
                timePoints.Add(n.EndSec);
            }

            var times = timePoints.ToArray();
            var sortedNotes = candidates.OrderBy(n => n.StartSec).ThenByDescending(n => n.MidiNote).ToList();

            int active1Note = -1;
            double active1Start = 0;
            float active1Vel = 0;

            int active2Note = -1;
            double active2Start = 0;
            float active2Vel = 0;

            void FlushVoice(List<ChiptuneNoteEvent> target, ref int activeNote, double activeStart, double endSec, float activeVel)
            {
                if (activeNote >= 0 && endSec - activeStart >= 0.01)
                {
                    target.Add(new ChiptuneNoteEvent(activeStart, endSec - activeStart, activeNote, activeVel));
                }

                activeNote = -1;
            }

            for (int i = 0; i < times.Length - 1; i++)
            {
                double segStart = times[i];
                double segEnd = times[i + 1];
                if (segEnd - segStart < 0.001)
                {
                    continue;
                }

                double mid = (segStart + segEnd) * 0.5;
                int p1Note = -1;
                float p1Vel = 0;
                int p2Note = -1;
                float p2Vel = 0;

                for (int j = 0; j < sortedNotes.Count; j++)
                {
                    var n = sortedNotes[j];
                    if (n.StartSec > mid)
                    {
                        break;
                    }

                    if (n.EndSec <= mid)
                    {
                        continue;
                    }

                    if (p1Note < 0 || n.MidiNote > p1Note)
                    {
                        if (p1Note >= 0 && p1Note != n.MidiNote)
                        {
                            if (p2Note < 0 || p1Note > p2Note)
                            {
                                p2Note = p1Note;
                                p2Vel = p1Vel;
                            }
                        }

                        p1Note = n.MidiNote;
                        p1Vel = n.Velocity;
                    }
                    else if (n.MidiNote != p1Note && (p2Note < 0 || n.MidiNote > p2Note))
                    {
                        p2Note = n.MidiNote;
                        p2Vel = n.Velocity;
                    }
                }

                if (p1Note != active1Note)
                {
                    FlushVoice(pulse1, ref active1Note, active1Start, segStart, active1Vel);
                    if (p1Note >= 0)
                    {
                        active1Note = p1Note;
                        active1Start = segStart;
                        active1Vel = p1Vel;
                    }
                }

                if (p2Note != active2Note)
                {
                    FlushVoice(pulse2, ref active2Note, active2Start, segStart, active2Vel);
                    if (p2Note >= 0)
                    {
                        active2Note = p2Note;
                        active2Start = segStart;
                        active2Vel = p2Vel;
                    }
                }
            }

            if (times.Length > 0)
            {
                double finalEnd = times[times.Length - 1];
                FlushVoice(pulse1, ref active1Note, active1Start, finalEnd, active1Vel);
                FlushVoice(pulse2, ref active2Note, active2Start, finalEnd, active2Vel);
            }
        }
    }
}
