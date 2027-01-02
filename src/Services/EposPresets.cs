// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// 五段数值来自 GSP 370 本机 EPOS Gaming Suite 的四个出厂 XML，内置后不再访问安装目录。
using System;
using System.Collections.Generic;

namespace RazerBatteryTray
{
    internal sealed class EposPresets
    {
        internal string Title, Key, Hint;
        internal AudioCurve Curve;

        private static EposPresets Create(string key, string title, params int[] raw)
        {
            var curve = new AudioCurve { EposKey = key };
            for (int i = 0; i < 10; i++) {
                double pos = Math.Max(0,i-1)/2.0;
                int lo = (int)pos, hi = Math.Min(4,lo+1);
                curve.Gains[i] = Math.Round((raw[lo]+(raw[hi]-raw[lo])*(pos-lo))*6.0/127,2);
            }
            return new EposPresets { Key=key, Title=title, Curve=curve,
                Hint="内置 EPOS · " + key + "\r\n原始滑块  " + String.Join(" / ",raw) +
                "\r\n假设滑块覆盖 63 Hz 至 16 kHz，±127 对应 ±6 dB，按倍频程插值。" +
                "\r\n仅换算 EQ，未模拟环绕、混响和降噪。" };
        }

        internal static List<EposPresets> Load(bool mic)
        {
            if (mic) return new List<EposPresets>();
            return new List<EposPresets> {
                Create("FLAT","平直",0,0,0,0,0),
                Create("MUSIC","音乐",127,0,-22,0,127),
                Create("MOVIE","电影",127,11,0,0,127),
                Create("ESPORT (TREBLE)","电竞",-127,0,43,127,127)
            };
        }
    }
}
