using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OmniBonk.Common.Audio8Bit;

namespace OmniBonk.Common.Tests
{
    public class MidiFileParserTests
    {
        [Fact]
        public void Parse_Format0_WithRunningStatusAndTempoAndDrums()
        {
            const ushort tpq = 480;
            // Tempo = 120 BPM (500,000 us/quarter) -> 1 quarter note = 0.5 s
            var track = new List<byte>();

            // Set Tempo meta event (0xFF 0x51 0x03 0x07 0xA1 0x20)
            WriteVlq(track, 0);
            track.AddRange(new byte[] { 0xFF, 0x51, 0x03, 0x07, 0xA1, 0x20 });

            // Bass note A2 (45) on ch 0 at tick 0
            WriteVlq(track, 0);
            track.AddRange(new byte[] { 0x90, 45, 100 });
            // Running status Note On for Lead A4 (69) at tick 0
            WriteVlq(track, 0);
            track.AddRange(new byte[] { 69, 110 });
            // Running status Note On for Harmony E5 (76) at tick 0
            WriteVlq(track, 0);
            track.AddRange(new byte[] { 76, 95 });

            // GM Drums on ch 9 (kick=36, snare=38, hihat=42)
            WriteVlq(track, 0);
            track.AddRange(new byte[] { 0x99, 36, 120 });

            // Advance 480 ticks (0.5 s): snare + close notes via velocity 0 running status
            WriteVlq(track, 480);
            track.AddRange(new byte[] { 38, 115 });
            WriteVlq(track, 0);
            track.AddRange(new byte[] { 42, 90 });

            WriteVlq(track, 0);
            track.AddRange(new byte[] { 0x80, 45, 0 });
            WriteVlq(track, 0);
            track.AddRange(new byte[] { 69, 0 });
            WriteVlq(track, 0);
            track.AddRange(new byte[] { 76, 0 });

            // End of Track
            WriteVlq(track, 0);
            track.AddRange(new byte[] { 0xFF, 0x2F, 0x00 });

            byte[] midi = BuildMidiFile(format: 0, division: tpq, track.ToArray());
            ChiptuneScore score = MidiFileParser.Parse(midi);

            Assert.Contains(score.TriangleBass, n => n.MidiNote == 45 && Math.Abs(n.StartSec - 0.0) < 0.01 && Math.Abs(n.DurationSec - 0.5) < 0.02);
            Assert.Contains(score.Pulse1, n => n.MidiNote == 76 && Math.Abs(n.DurationSec - 0.5) < 0.02);
            Assert.Contains(score.Pulse2, n => n.MidiNote == 69 && Math.Abs(n.DurationSec - 0.5) < 0.02);

            Assert.Contains(score.Drums, d => d.Kind == ChiptuneDrumKind.Kick && Math.Abs(d.TimeSec - 0.0) < 0.01);
            Assert.Contains(score.Drums, d => d.Kind == ChiptuneDrumKind.Snare && Math.Abs(d.TimeSec - 0.5) < 0.02);
            Assert.Contains(score.Drums, d => d.Kind == ChiptuneDrumKind.HiHat && Math.Abs(d.TimeSec - 0.5) < 0.02);
        }

        [Fact]
        public void Parse_Format1_MultiTrack_WithTempoChange()
        {
            const ushort tpq = 480;

            // Track 0: tempo map (120 BPM at tick 0, 240 BPM at tick 480)
            var tempoTrack = new List<byte>();
            WriteVlq(tempoTrack, 0);
            tempoTrack.AddRange(new byte[] { 0xFF, 0x51, 0x03, 0x07, 0xA1, 0x20 }); // 500,000 us = 120 BPM
            WriteVlq(tempoTrack, 480);
            tempoTrack.AddRange(new byte[] { 0xFF, 0x51, 0x03, 0x03, 0xD0, 0x90 }); // 250,000 us = 240 BPM
            WriteVlq(tempoTrack, 0);
            tempoTrack.AddRange(new byte[] { 0xFF, 0x2F, 0x00 });

            // Track 1: melody note C5 (72) ticks 0..480 (0.5s), then D5 (74) ticks 480..960 (0.25s at 240 BPM!)
            var melodyTrack = new List<byte>();
            WriteVlq(melodyTrack, 0);
            melodyTrack.AddRange(new byte[] { 0x90, 72, 100 });
            WriteVlq(melodyTrack, 480);
            melodyTrack.AddRange(new byte[] { 0x80, 72, 0 });
            WriteVlq(melodyTrack, 0);
            melodyTrack.AddRange(new byte[] { 0x90, 74, 100 });
            WriteVlq(melodyTrack, 480);
            melodyTrack.AddRange(new byte[] { 0x80, 74, 0 });
            WriteVlq(melodyTrack, 0);
            melodyTrack.AddRange(new byte[] { 0xFF, 0x2F, 0x00 });

            byte[] midi = BuildMidiFile(format: 1, division: tpq, tempoTrack.ToArray(), melodyTrack.ToArray());
            ChiptuneScore score = MidiFileParser.Parse(midi);

            Assert.Equal(2, score.Pulse1.Count);
            Assert.Equal(72, score.Pulse1[0].MidiNote);
            Assert.InRange(score.Pulse1[0].DurationSec, 0.49, 0.51);
            Assert.Equal(74, score.Pulse1[1].MidiNote);
            Assert.InRange(score.Pulse1[1].StartSec, 0.49, 0.51);
            Assert.InRange(score.Pulse1[1].DurationSec, 0.24, 0.26);
        }

        [Fact]
        public void Parse_InvalidHeader_ThrowsInvalidDataException()
        {
            byte[] bad = System.Text.Encoding.ASCII.GetBytes("NOTAMIDIFILE123456");
            Assert.Throws<InvalidDataException>(() => MidiFileParser.Parse(bad));
        }

        private static byte[] BuildMidiFile(ushort format, ushort division, params byte[][] tracks)
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);

            bw.Write(System.Text.Encoding.ASCII.GetBytes("MThd"));
            WriteBigEndianUInt32(bw, 6);
            WriteBigEndianUInt16(bw, format);
            WriteBigEndianUInt16(bw, (ushort)tracks.Length);
            WriteBigEndianUInt16(bw, division);

            foreach (byte[] track in tracks)
            {
                bw.Write(System.Text.Encoding.ASCII.GetBytes("MTrk"));
                WriteBigEndianUInt32(bw, (uint)track.Length);
                bw.Write(track);
            }

            return ms.ToArray();
        }

        private static void WriteBigEndianUInt16(BinaryWriter bw, ushort value)
        {
            bw.Write((byte)(value >> 8));
            bw.Write((byte)(value & 0xFF));
        }

        private static void WriteBigEndianUInt32(BinaryWriter bw, uint value)
        {
            bw.Write((byte)((value >> 24) & 0xFF));
            bw.Write((byte)((value >> 16) & 0xFF));
            bw.Write((byte)((value >> 8) & 0xFF));
            bw.Write((byte)(value & 0xFF));
        }

        private static void WriteVlq(List<byte> target, uint value)
        {
            var stack = new Stack<byte>();
            stack.Push((byte)(value & 0x7F));
            value >>= 7;
            while (value > 0)
            {
                stack.Push((byte)((value & 0x7F) | 0x80));
                value >>= 7;
            }

            while (stack.Count > 0)
            {
                target.Add(stack.Pop());
            }
        }
    }
}
