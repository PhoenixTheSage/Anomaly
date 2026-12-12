using System;
using System.Collections.Generic;
using ClientPlugin.Buffers;

namespace ClientPlugin.Backend;

// Descriptions may be requested before a device exists. Only Flush, on the
// renderer callback, creates resources or submits clears.
static class GuestCatalogTargets
{
    sealed class Target
    {
        internal string Owner;
        internal bool DxRegistered;
        internal int DxgiFormat;
        internal int Width, Height, Format, AppliedWidth, AppliedHeight, AppliedFormat;
        internal ulong Image;
        internal long Epoch;
        internal float[] Clear;
    }
    static object Gate => BufferCatalog.SyncRoot;
    static readonly Dictionary<string, Target> Targets = new Dictionary<string, Target>(StringComparer.OrdinalIgnoreCase);
    static readonly List<Tuple<long, ulong>> Releases = new List<Tuple<long, ulong>>();

    internal static bool Ensure(string owner, string name, int width, int height, int dxgiFormat)
    {
        if(!ClientPlugin.Contracts.CatalogContract.ColorFormat(dxgiFormat,out int dxgi,out int format))return false;
        if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(name) || width < 1 || height < 1) return false;
        owner = owner.Trim(); name = name.Trim();
        lock (Gate)
        {
            if (!BufferCatalog.Reserve(owner, name)) return false;
            if (!Targets.TryGetValue(name, out var target))
            {
                BufferCatalog.Set(name, null);
                Targets.Add(name, target = new Target { Owner = owner });
            }
            if (!string.Equals(target.Owner, owner, StringComparison.OrdinalIgnoreCase)) return false;
            if(target.Width!=width||target.Height!=height||target.DxgiFormat!=dxgi)target.DxRegistered=false;
            target.Width = width; target.Height = height; target.Format = format;target.DxgiFormat=dxgi;
            return true;
        }
    }

    internal static bool Contains(string name){lock(Gate)return name!=null&&Targets.ContainsKey(name.Trim());}
    internal static void MarkDx11(string name){lock(Gate)if(Targets.TryGetValue(name,out var target))target.DxRegistered=true;}
    internal static void ReplayDx11(bool reset=false)
    {
        lock(Gate)
        {
            foreach(var pair in new List<KeyValuePair<string,Target>>(Targets))
            {
                var t=pair.Value;
                if(reset)t.DxRegistered=false;
                if(!t.DxRegistered)
                {
                    if(!Dx11Call.Try("ClientPlugin.Buffers.Dx11CatalogImages","EnsureColorTarget",new object[]{t.Owner,pair.Key,t.Width,t.Height,t.DxgiFormat},out var result)||result is not true)
                        throw new InvalidOperationException("DX11 refused queued catalog target: "+pair.Key);
                    t.DxRegistered=true;
                }
                if(t.Clear!=null&&Dx11Call.Call("ClientPlugin.Buffers.Dx11CatalogImages","ClearColorTarget",pair.Key,t.Clear[0],t.Clear[1],t.Clear[2],t.Clear[3]))t.Clear=null;
            }
        }
    }

    internal static void Clear(string name, float r, float g, float b, float a)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        foreach (float value in new[] { r, g, b, a })
            if (float.IsNaN(value) || float.IsInfinity(value)) throw new ArgumentOutOfRangeException(nameof(value));
        lock (Gate)
            if (Targets.TryGetValue(name, out var target)) target.Clear = new[] { r, g, b, a };
    }

    internal static void Release(string owner, string name = null)
    {
        lock (Gate)
        {
            var removed = new List<string>();
            foreach (var pair in Targets)
                if ((name == null || string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)) && string.Equals(pair.Value.Owner, owner, StringComparison.OrdinalIgnoreCase))
                {
                    if (pair.Value.Image != 0) Releases.Add(Tuple.Create(pair.Value.Epoch, pair.Value.Image));
                    BufferCatalog.Forget(owner, pair.Key); removed.Add(pair.Key);
                }
            foreach (string key in removed) Targets.Remove(key);
        }
    }

    internal static void Flush()
    {
        long epoch = GuestBridgeClient.ResourceEpoch;
        if (epoch == 0) return;
        lock (Gate)
        {
            foreach (var image in Releases) if (image.Item1 == epoch) GuestBridgeClient.ResourceCommand(1, image.Item2);
            Releases.Clear();
            foreach (var pair in Targets)
            {
                var target = pair.Value;
                bool fresh = target.Epoch != epoch || target.Image == 0;
                if (fresh) target.Image = 0;
                if (fresh || target.Width != target.AppliedWidth || target.Height != target.AppliedHeight || target.Format != target.AppliedFormat)
                {
                    if (!GuestBridgeClient.SupportsPacketFlags(GuestBridgeClient.ResourceCommands))
                        throw new NotSupportedException("Update SE-Vulkan native library: catalog targets require guest feature bit13.");
                    if (target.Image == 0) target.Image = GuestBridgeClient.AllocateImage(target.Width, target.Height, 1, null, target.Format);
                    else GuestBridgeClient.CreateImage(target.Image, target.Width, target.Height, 1, target.Format);
                    target.AppliedWidth = target.Width; target.AppliedHeight = target.Height; target.AppliedFormat = target.Format; target.Epoch = epoch;
                    if (target.Clear == null) target.Clear = new float[4];
                }
                if (target.Clear != null)
                {
                    if (!GuestBridgeClient.ResourceCommand(3, target.Image, GuestBridgeClient.SupportsPacketFlags(GuestStageBindings.Feature)?0:1, target.Clear))
                        throw new InvalidOperationException("SE-Vulkan refused catalog target clear: " + pair.Key);
                    target.Clear = null;
                }
                string name=pair.Key;ulong id=target.Image;int width=target.Width,height=target.Height,format=target.Format;
                BufferCatalog.Set(name,new GuestRendererImage(id,width,height,1,false,target.DxgiFormat,()=>{
                    lock(Gate)return Targets.TryGetValue(name,out var current)&&ReferenceEquals(current,target)&&target.Epoch==epoch&&target.Image==id&&target.AppliedWidth==width&&target.AppliedHeight==height&&target.AppliedFormat==format;
                }));
            }
        }
    }
}
