using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Hax.Orbits;
using Keen.Game2.Simulation.GameSystems.ProjectileSystems;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Data;
using SE2Core;

namespace HaxOrbital.Game;

// SE2 advances traveling shots in a separate sweep after physics. Its motor
// rewrites the forward velocity, so gravity belongs in the inertial term.
internal static class ProjectileGravity
{
    delegate void Advance(HashSet<DEntityContext> shots,ReadOnlySpan<GravitySource> sources);
    static Advance? advance;
    static Feature feature=null!;

    internal static void Declare(Feature flight)
    {
        feature=Feature.Define("Orbital projectile gravity",f=>{
            var system=typeof(ProjectileSystemSessionComponent);
            var data=f.NeedType(system.FullName+"+SimulatedProjectileData");
            var velocity=f.NeedField(data,"InheritedVelocity");
            var active=f.NeedField(system,"_activeSimulatedProjectiles");
            f.Need("4.1 simulated projectile layout",()=>{
                if(data?.IsValueType!=true || velocity?.FieldType!=typeof(Vector3) ||
                    active?.FieldType!=typeof(HashSet<DEntityContext>))return false;
                advance=(Advance)typeof(ProjectileGravity).GetMethod(nameof(BindVelocity),
                    BindingFlags.Static|BindingFlags.NonPublic)!.MakeGenericMethod(data).Invoke(null,null)!;
                return true;
            });
            f.Prefix(system,"SimulateProjectiles",typeof(ProjectileGravity),nameof(BeforeSweep),args:[]);
        },flight);
    }

    static Advance BindVelocity<T>() where T:unmanaged
    {
        var drift=AccessTools.StructFieldRefAccess<T,Vector3>("InheritedVelocity");
        return (shots,sources)=>{
            foreach(var shot in shots)
            {
                if(!shot.TryGet<WorldTransform>(out var pose) || shot.Has<DynamicTag>())continue;
                var p=pose.Position;
                var field=GravityField.At(sources,new(p.X,p.Y,p.Z));
                if(field.Primary<0 || !field.Acceleration.IsFinite)continue;
                ref var data=ref shot.TryGetWritePtr<T>();
                if(Unsafe.IsNullRef(ref data))continue;
                ref var velocity=ref drift(ref data);
                var dv=field.Acceleration/60;
                var next=velocity+new Vector3((float)dv.X,(float)dv.Y,(float)dv.Z);
                if(float.IsFinite(next.LengthSquared()))velocity=next;
            }
        };
    }

    static void BeforeSweep(ProjectileSystemSessionComponent __instance,HashSet<DEntityContext> ____activeSimulatedProjectiles)
    {
        if(feature?.On!=true || advance==null)return;
        try
        {
            if(Sessions.Server is not {} session || session.Scene!=__instance.Entity.Scene)return;
            var sources=FlightServer.CurrentField(session);
            if(!sources.IsEmpty)advance(____activeSimulatedProjectiles,sources);
        }
        catch(Exception error){Feature.HookFailed(typeof(ProjectileGravity),nameof(BeforeSweep),error);}
    }
}
