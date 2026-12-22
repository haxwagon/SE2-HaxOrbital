using Hax.Orbits;

namespace Hax.Asteroids;

// A measured impulse at a world-space point. A mounted load is valid only
// while the original joint is still present. Contacts need no such joint.
public readonly record struct AssemblyImpulse(Vector3d Point,Vector3d NewtonSeconds,Guid Joint=default);

public sealed partial class OrbitalWorld
{
    public bool ApplyImpulses(RockIdentity key,long revision,ReadOnlySpan<AssemblyImpulse> loads)
    {
        if(Mode!=OrbitalMode.Running || loads.IsEmpty || !assemblies.TryGetValue(key.Id,out var assembly) ||
            key!=assembly.Rock || revision!=assembly.Revision ||
            !assembly.Measure(out var mass,out var center,out _))return false;
        var body=field!.Bodies.Single(b=>b.Id==key.Id);
        if(body.Inactive)return false;
        Vector3d impulse=default,torque=default;
        foreach(var load in loads)
        {
            var lever=load.Point-body.State.Position;
            if(!load.NewtonSeconds.IsFinite || !lever.IsFinite || lever.Length>body.Radius+1e-5 ||
               load.Joint!=Guid.Empty && !assembly.Grids.Any(g=>g.Joint==load.Joint))return false;
            impulse+=load.NewtonSeconds;
            torque+=Vector3d.Cross(lever,load.NewtonSeconds);
        }

        // Approximate the rock and each grid by a solid sphere. Shift each
        // inertia tensor to the shared center of mass, in world coordinates.
        Vector3d x=default,y=default,z=default;
        void Add(double m,double radius,Vector3d point)
        {
            var d=assembly.Orientation.Apply(point-center);
            double moment=m*(.4*radius*radius+d.LengthSquared);
            x+=new Vector3d(moment,0,0)-d*(m*d.X);
            y+=new Vector3d(0,moment,0)-d*(m*d.Y);
            z+=new Vector3d(0,0,moment)-d*(m*d.Z);
        }
        Add(assembly.RockMass,assembly.RockRadius,assembly.RockCenter);
        foreach(var g in assembly.Grids)Add(g.Mass,g.Radius,g.LocalCenter);
        var yz=Vector3d.Cross(y,z);
        double det=Vector3d.Dot(x,yz);
        if(!(det>0 && double.IsFinite(det)))return false;
        var spin=assembly.AngularVelocity+new Vector3d(Vector3d.Dot(yz,torque),
            Vector3d.Dot(Vector3d.Cross(z,x),torque),Vector3d.Dot(Vector3d.Cross(x,y),torque))/det;
        if(!double.IsFinite(spin.Length*10))return false;
        var next=body.State.AfterDeltaV(impulse/mass);
        if(!field.Replace(body with{State=next},false))return false;
        assemblies[key.Id]=assembly with{AngularVelocity=spin};
        signals.Remove(key.Id);
        return true;
    }
}
