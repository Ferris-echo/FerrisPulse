// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// Equalizer APO 数值子集。只输出重新生成的指令，禁止透传 Include、VSTPlugin 等指令。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RazerBatteryTray
{
    public sealed class AudioCurve
    {
        public static readonly int[] Hz = { 31, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };
        public double[] Gains = new double[10];
        public double Preamp;
        public bool Headroom = true;
        public string Filters = "";
        public string EposKey;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private const string Number = @"([-+]?\d+(?:\.\d+)?)";

        private static double Range(double n, double min, double max)
        {
            if (!(n >= min && n <= max))
                throw new FormatException("参数超出范围 " + min + " ～ " + max);
            return n;
        }

        private static double Read(string text, double min, double max)
        {
            return Range(double.Parse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, Inv), min, max);
        }

        public static AudioCurve Preset(int index)
        {
            AudioCurve c = new AudioCurve();
            switch (index)
            {
                case 0: break;
                case 1: c.Gains = new double[] { 1,1,0,-1,0,1,1,0,2,2 }; break;
                case 2: c.Gains = new double[] { 5,4,2,-1,-2,0,2,2,-1,-2 }; break;
                case 3: c.Gains = new double[] { -4,-4,-3,-2,0,1,3,3,2,0 }; break;
                case 4: c.Gains = new double[] { -5,-4,-2,0,2,3,3,1,-1,-2 }; break;
                // GSP 370 listening presets, not measured frequency-response corrections.
                case 5: c.Gains = new double[] { -2,-3,-2,-1,0,1,1.5,1,0,-1 }; break;
                case 6: c.Gains = new double[] { -9,-8,-6,-3,-1,2,4,2,-2,-3 }; break;
                case 7: c.Gains = new double[] { 5,5,4,1,0,-1,-1,-2,-2,-3 }; break;
                default: throw new ArgumentOutOfRangeException("index");
            }
            return c;
        }

        public static AudioCurve VoicePreset()
        {
            // Emphasize consonants while reducing low-mid masking.
            return new AudioCurve { Gains = new double[] { -12,-10,-8,-6,-3,0,4,5,1,-4 } };
        }

        internal static readonly string[] VoiceNames = { "自然", "清晰", "低沉", "自定义 1", "自定义 2" };
        internal static AudioCurve MicrophonePreset(int index)
        {
            switch (index)
            {
                case 0: return new AudioCurve();
                case 1: return VoicePreset();
                case 2: return new AudioCurve { Gains = new double[] { -6,0,4,5,3,0,-3,-5,-7,-9 } };
                default: throw new ArgumentOutOfRangeException("index");
            }
        }

        internal AudioCurve MicComparison(bool attenuate)
        {
            double applied=double.Parse(Render().Split('\r')[0].Split(' ')[1],Inv);
            if (!attenuate) return new AudioCurve { Preamp=Math.Min(0,applied),Headroom=false };
            return new AudioCurve { Gains=(double[])Gains.Clone(), Filters=Filters,
                Preamp=Math.Max(-60,applied-24), Headroom=false };
        }

        internal AudioCurve BassCheck()
        {
            var copy = (AudioCurve)MemberwiseClone();
            copy.Gains = (double[])Gains.Clone();
            // Preserve the same preamp even when the largest boost was in the bass.
            copy.Preamp = double.Parse(Render().Split('\r')[0].Split(' ')[1], Inv);
            for (int i=0; i<5; i++) copy.Gains[i]=Math.Max(-24,Gains[i]-20);
            return copy;
        }

        private void Graphic(string text)
        {
            List<double> freq = new List<double>(), gain = new List<double>();
            foreach (string part in text.Split(';'))
            {
                string[] pair = Regex.Split(part.Trim(), @"\s+");
                if (pair.Length != 2) throw new FormatException("GraphicEQ 需要频率与增益。");
                double f = Read(pair[0], 1, 96000);
                if (freq.Count > 0 && freq[freq.Count - 1] >= f) throw new FormatException("频率必须递增。");
                freq.Add(f);
                gain.Add(Read(pair[1], -24, 12));
            }
            for (int i = 0; i < Hz.Length; i++)
            {
                int j = freq.FindIndex(delegate(double f) { return f >= Hz[i]; });
                if (j < 0) Gains[i] = gain[gain.Count-1];
                else if (j == 0) Gains[i] = gain[0];
                else
                {
                    double pos = Math.Log(Hz[i] / freq[j-1]) / Math.Log(freq[j] / freq[j-1]);
                    Gains[i] = Math.Round(gain[j-1] + pos * (gain[j] - gain[j-1]), 2);
                }
            }
        }

        // Canonical PEQ (AutoEQ PK / low and high shelves). Positive gains may overlap.
        private static string Normalize(string text, out double boost)
        {
            boost = 0;
            StringBuilder result = new StringBuilder();
            int index = 0;
            foreach (string raw in (text ?? "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                Match m = Regex.Match(line, @"^Filter\s*\d*\s*:\s*ON\s+(PK|PEQ|LSC|HSC|LS|HS)\s+Fc\s+" +
                    Number + @"\s*Hz\s+Gain\s+" + Number + @"\s*dB\s+Q\s+" + Number + "$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (!m.Success || ++index > 20)
                    throw new FormatException("仅接受最多 20 个 ON 滤波器，需填写 Fc、Gain、Q。");
                double f = Read(m.Groups[2].Value, 10, 24000);
                double g = Read(m.Groups[3].Value, -24, 12);
                double q = Read(m.Groups[4].Value, 0.1, 30);
                boost += Math.Max(g, 0);
                result.AppendFormat(Inv, "Filter {0}: ON {1} Fc {2:0.###} Hz Gain {3:0.###} dB Q {4:0.###}\r\n",
                    index, m.Groups[1].Value.ToUpperInvariant(), f, g, q);
            }
            return result.ToString();
        }

        public static AudioCurve Parse(string text)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > 65536) throw new FormatException("文件为空或过大。");
            AudioCurve curve = new AudioCurve();
            bool graphic = false, preamp = false;
            StringBuilder filters = new StringBuilder();
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                Match m = Regex.Match(line, @"^Preamp:\s*" + Number + @"\s*dB$", RegexOptions.IgnoreCase);
                if (!preamp && m.Success)
                {
                    curve.Preamp = Read(m.Groups[1].Value, -60, 12);
                    preamp = true;
                }
                else if (!graphic && line.StartsWith("GraphicEQ:", StringComparison.OrdinalIgnoreCase))
                {
                    curve.Graphic(line.Substring(10));
                    graphic = true;
                }
                else filters.AppendLine(line);
            }
            double boost;
            curve.Filters = Normalize(filters.ToString(), out boost);
            if (!graphic && curve.Filters.Length == 0 && !preamp) throw new FormatException("没有发现 EQ 数据。");
            return curve;
        }

        public string Render()
        {
            double boost;
            string filters = Normalize(Filters, out boost);
            if (Gains == null || Gains.Length != Hz.Length) throw new FormatException("需要 10 个频段。");
            double peak = 0;
            StringBuilder bands = new StringBuilder();
            for (int i = 0; i < Hz.Length; i++)
            {
                double gain = Range(Gains[i], -24, 12);
                peak = Math.Max(peak, gain);
                if (i > 0) bands.Append("; ");
                bands.AppendFormat(Inv, "{0} {1:0.##}", Hz[i], gain);
            }
            double applied = Range(Preamp, -60, 12);
            if (Headroom) applied = Math.Min(applied, -peak - boost);
            if (applied < -60) throw new FormatException("叠加增益太高，请减少提升的频段。");
            return "Preamp: " + applied.ToString("0.##", Inv) + " dB\r\nGraphicEQ: " + bands + "\r\n" + filters;
        }
    }
}
