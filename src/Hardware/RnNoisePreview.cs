// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// Private monitor path only. All callbacks and buffers belong to one capture worker.
using System;
using System.Runtime.InteropServices;

namespace RazerBatteryTray
{
    internal sealed class RnNoisePreview : IDisposable
    {
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        private static extern IntPtr LoadLibraryEx(string file,IntPtr reserved,uint flags);
        [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Ansi)]
        private static extern IntPtr GetProcAddress(IntPtr library,string name);
        [DllImport("kernel32.dll")]
        private static extern bool FreeLibrary(IntPtr library);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr Dispatch(IntPtr effect,int op,int index,IntPtr value,IntPtr data,float opt);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr Entry(Dispatch callback);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void Replace(IntPtr effect,IntPtr inputs,IntPtr outputs,int count);

        [StructLayout(LayoutKind.Sequential)]
        private struct Effect
        {
            public int Magic;
            public IntPtr Dispatcher,Process,Set,Get;
            public int Programs,Params,Inputs,Outputs,Flags;
            public IntPtr Reserved1,Reserved2;
            public int Delay,Q1,Q2;
            public float Ratio;
            public IntPtr Instance,User;
            public int Id,Version;
            public IntPtr Replacing;
        }

        private const int Block=480;
        private static readonly Dispatch Host=delegate(IntPtr e,int op,int i,IntPtr v,IntPtr p,float f) {
            return new IntPtr(op==1 ? 2400 : op==16 ? 48000 : op==17 ? Block : 0);
        };
        private readonly float[] buffer=new float[Block];
        private IntPtr module,effect,storage,inputs,outputs,left,right;
        private Dispatch dispatch;
        private Replace replace;
        private bool opened,running;

        private void Send(int op,int value,float opt)
        {
            dispatch(effect,op,0,new IntPtr(value),IntPtr.Zero,opt);
        }

        internal RnNoisePreview()
        {
            try {
                module=LoadLibraryEx(RnNoise.VerifiedPath(),IntPtr.Zero,0x900);
                if (module==IntPtr.Zero) throw new InvalidOperationException("RNNoise 加载失败");
                IntPtr entry=GetProcAddress(module,"VSTPluginMain");
                if (entry==IntPtr.Zero) throw new InvalidOperationException("RNNoise 入口缺失");
                effect=((Entry)Marshal.GetDelegateForFunctionPointer(entry,typeof(Entry)))(Host);
                if (effect==IntPtr.Zero) throw new InvalidOperationException("RNNoise 初始化失败");
                var fx=(Effect)Marshal.PtrToStructure(effect,typeof(Effect));
                if (fx.Magic!=0x56737450 || fx.Inputs<1 || fx.Inputs>2 || fx.Outputs!=fx.Inputs)
                    throw new InvalidOperationException("RNNoise 声道不兼容");
                dispatch=(Dispatch)Marshal.GetDelegateForFunctionPointer(fx.Dispatcher,typeof(Dispatch));
                replace=(Replace)Marshal.GetDelegateForFunctionPointer(fx.Replacing,typeof(Replace));
                // The mono build can advertise two pins. Mirror the source, read pin 0.
                storage=Marshal.AllocHGlobal(4*IntPtr.Size+4*Block*4);
                inputs=storage;
                outputs=inputs+2*IntPtr.Size;
                left=outputs+2*IntPtr.Size;
                right=left+Block*4;
                Marshal.WriteIntPtr(inputs,left);
                Marshal.WriteIntPtr(inputs,IntPtr.Size,right);
                Marshal.WriteIntPtr(outputs,right+Block*4);
                Marshal.WriteIntPtr(outputs,IntPtr.Size,right+Block*8);
                Send(0,0,0); opened=true;
                Send(10,0,48000); Send(11,Block,0); Send(12,1,0); running=true;
                Send(71,0,0);
            } catch { Dispose(); throw; }
        }

        internal void Process(short[] samples,int count)
        {
            if (!running || count<0 || count>samples.Length) throw new InvalidOperationException();
            for(int pos=0;pos<count;pos+=Block) {
                int n=Math.Min(Block,count-pos);
                for(int i=0;i<n;i++) buffer[i]=samples[pos+i]/32768f;
                Marshal.Copy(buffer,0,left,n);
                Marshal.Copy(buffer,0,right,n);
                replace(effect,inputs,outputs,n);
                Marshal.Copy(right+Block*4,buffer,0,n);
                for(int i=0;i<n;i++) samples[pos+i]=(short)Math.Round(Math.Max(-32768,Math.Min(32767,buffer[i]*32768.0)));
            }
        }

        public void Dispose()
        {
            if (running) { Send(72,0,0); Send(12,0,0); running=false; }
            if (opened) { Send(1,0,0); opened=false; }
            if (storage!=IntPtr.Zero) { Marshal.FreeHGlobal(storage); storage=IntPtr.Zero; }
            if (module!=IntPtr.Zero) { FreeLibrary(module); module=IntPtr.Zero; }
        }
    }
}
