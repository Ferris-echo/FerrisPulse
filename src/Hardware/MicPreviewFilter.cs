// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// 仅处理送往本机耳机的 48 kHz 单声道副本。系统录音电平在本级之前测量。
using System;
using System.Collections.Generic;
using System.Globalization;

namespace RazerBatteryTray
{
    internal sealed class MicPreviewFilter
    {
        private sealed class Band
        {
            private readonly double b0,b1,b2,a1,a2;
            private double x,y;
            public Band(string type,double hz,double db,double q)
            {
                double w=Math.PI*Math.Min(23999,hz)/24000, c=Math.Cos(w), a=Math.Pow(10,db/40);
                double alpha=Math.Sin(w)/(2*q), norm;
                if (type=="PK" || type=="PEQ") {
                    norm=1+alpha/a;
                    b0=(1+alpha*a)/norm; b1=a1=-2*c/norm;
                    b2=(1-alpha*a)/norm; a2=(1-alpha/a)/norm;
                } else {
                    double sign=type.StartsWith("L",StringComparison.Ordinal) ? 1 : -1;
                    double u=a+1,v=a-1,t=2*Math.Sqrt(a)*alpha;
                    norm=u+sign*v*c+t;
                    b0=a*(u-sign*v*c+t)/norm; b1=2*a*(sign*v-u*c)/norm;
                    b2=a*(u-sign*v*c-t)/norm;
                    a1=-2*(sign*v+u*c)/norm; a2=(u+sign*v*c-t)/norm;
                }
            }
            public double Tick(double s)
            {
                double z=b0*s+x;
                x=b1*s-a1*z+y;
                y=b2*s-a2*z;
                return z;
            }
        }

        private readonly List<Band> bands=new List<Band>();
        internal readonly bool Neural;
        private readonly double gain;
        private static double Value(string s) { return double.Parse(s,CultureInfo.InvariantCulture); }

        public MicPreviewFilter(AudioCurve curve,int mode)
        {
            Neural=mode==RnNoise.Mode;
            if (Neural) RnNoise.VerifiedPath();
            string rendered=curve.Render();
            gain=Math.Pow(10,Value(rendered.Split(' ')[1])/20);
            // Approximate the ten graphic bands using octave-wide peaking filters.
            for(int i=0;i<AudioCurve.Hz.Length;i++)
                if (curve.Gains[i]!=0) bands.Add(new Band("PK",AudioCurve.Hz[i],curve.Gains[i],1.414));
            foreach(string line in rendered.Split('\n')) {
                int start=line.IndexOf(": ON ",StringComparison.Ordinal);
                if (start<0) continue;
                string[] p=line.Substring(start+5).Trim().Split(' ');
                bands.Add(new Band(p[0],Value(p[2]),p.Length>5 ? Value(p[5]) : 0,
                    p.Length>8 ? Value(p[8]) : Math.Sqrt(0.5)));
            }
        }

        public void Process(short[] samples,int count)
        {
            for(int i=0;i<count;i++) {
                double s=samples[i];
                foreach(Band b in bands) s=b.Tick(s);
                samples[i]=(short)Math.Round(Math.Max(-32768,Math.Min(32767,s*gain)));
            }
        }
    }
}
