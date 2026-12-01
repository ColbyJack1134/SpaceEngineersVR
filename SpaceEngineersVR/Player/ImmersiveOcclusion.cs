using System;
using System.Collections;
using System.Collections.Generic;
using SpaceEngineersVR.Plugin;
using VRage.Render.Scene;

namespace SpaceEngineersVR.Player
{
    internal sealed class ImmersiveOcclusion : IDisposable
    {
        private readonly List<MyActor> hidden=new List<MyActor>();
        private readonly List<Action> restore=new List<Action>();
        private static readonly long skip=SkipFlags();
        private static readonly HashSet<uint> diagnosed=new HashSet<uint>();
        private static readonly HashSet<uint> failed=new HashSet<uint>();
        private static bool restoreFailed;
        private static long SkipFlags()
        {
            var field=RemoteScene.ProxyFlags;
            try { return field==null ? 0:Convert.ToInt64(Enum.Parse(field.FieldType,"SkipInMainView, SkipInForward, SkipInDepth")); }
            catch(ArgumentException) { return 0; }
        }

        private bool HideMaterials(MyActor actor,string[] materials)
        {
            if(materials==null || skip==0 || RemoteScene.RenderableOf==null) return false;
            var renderable=RemoteScene.RenderableOf.Invoke(actor,null);
            if(renderable==null || !(CockpitRender.Member(renderable,"Lods") is IEnumerable lods)) return false;
            bool found=false;
            foreach(object lod in lods)
            {
                if(!(CockpitRender.Member(lod,"RenderableProxies") is IEnumerable proxies)) continue;
                foreach(object proxy in proxies)
                {
                    object material=CockpitRender.Member(proxy,"Material");
                    if(Convert.ToInt32(CockpitRender.Member(material,"Index"))<0) continue;
                    if(Array.IndexOf(materials,CockpitRender.Member(CockpitRender.Member(material,"Info"),"Name").ToString())<0) continue;
                    found=true;
                    object saved=RemoteScene.ProxyFlags.GetValue(proxy);
                    object masked=Enum.ToObject(RemoteScene.ProxyFlags.FieldType,Convert.ToInt64(saved)|skip);
                    RemoteScene.ProxyFlags.SetValue(proxy,masked);
                    restore.Add(()=> { if(Equals(RemoteScene.ProxyFlags.GetValue(proxy),masked)) RemoteScene.ProxyFlags.SetValue(proxy,saved); });
                }
            }
            return found;
        }

        internal static bool ProbeMaterials(uint id,string[] materials)
        {
            var actor=MyIDTracker<MyActor>.FindByID(id);
            if(actor==null) return false;
            using(var scope=new ImmersiveOcclusion()) return scope.HideMaterials(actor,materials);
        }

        internal static ImmersiveOcclusion Hide(CameraRig.Frame frame)
        {
            var scope=new ImmersiveOcclusion();
            if(frame?.HiddenActors==null) return scope;
            try
            {
                foreach(uint id in frame.HiddenActors)
                {
                    var actor=MyIDTracker<MyActor>.FindByID(id);
                    if(actor==null || !actor.IsVisible) continue;
                    bool matched;
                    try { matched=scope.HideMaterials(actor,frame.HiddenMaterials); }
                    catch(Exception ex)
                    {
                        matched=false;
                        if(failed.Add(id)) Logger.Warning(ex,"Immersive camera cutout unavailable; hiding camera actor");
                    }
                    if(frame.HiddenMaterials!=null && diagnosed.Add(id))
                        Logger.Info("Immersive camera cutout actor "+id+": matched="+matched+", proxy access="+(RemoteScene.RenderableOf!=null && skip!=0));
                    if(matched) continue;
                    scope.hidden.Add(actor);
                    actor.SetVisibility(false);
                    actor.UpdateBeforeDraw();
                }
            }
            catch { scope.Dispose(); throw; }
            return scope;
        }

        public void Dispose()
        {
            for(int i=restore.Count-1;i>=0;i--)
            {
                try { restore[i](); }
                catch(Exception ex)
                {
                    if(!restoreFailed) Logger.Warning(ex,"Immersive camera cutout restore failed");
                    restoreFailed=true;
                }
            }
            restore.Clear();
            foreach(var actor in hidden)
            {
                actor.SetVisibility(true);
                actor.UpdateBeforeDraw();
            }
            hidden.Clear();
        }
    }
}
