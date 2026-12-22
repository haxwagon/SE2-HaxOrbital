using Keen.Game2.Simulation.GameSystems.Movement;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core;
using Keen.VRage.Core.Services.GameSessions;
using Keen.VRage.DCS.Components;
using Keen.Game2.Simulation;
using Keen.VRage.Multiplayer;
using Keen.VRage.Physics;
using Keen.VRage.Physics.World;
using SE2Core;
using System.Runtime.CompilerServices;

namespace HaxOrbital.Game;

// The Havok scene consumes these settings once, during world creation.
// Never lower a cap on an existing body or edit the shared game definition.
internal static class FlightLimits
{
    internal static readonly bool Requested = GameVersion.Running == new Version(4,1,1,97);
    const float TrialSpeed = 2500;
    internal sealed record Envelope(float Stock, float Limit, float Eva, bool Server);
    static readonly ConditionalWeakTable<IVelocityLimitProvider,Envelope> applied = new();
    internal static Envelope? Read(Session session) =>
        session.ExternalServices.TryGet<IVelocityLimitProvider>() is {} provider && applied.TryGetValue(provider,out var cap)
            ? cap : null;

    internal static void Declare(Feature f) =>
        f.Prefix("Keen.VRage.Physics.Havok.HavokPhysicsEngineComponent","AddToSession",
            typeof(FlightLimits),nameof(Configure),
            args:[typeof(SessionBuilder),typeof(SceneSettings).MakeByRefType(),typeof(ushort?)]);

    static void Configure(SessionBuilder session, ref SceneSettings settings)
    {
        if (!Requested) return;
        string side=session.IsServer?"Server":"Client";
        void Skip(string reason)=>Log.Write($"Orbit test {side} skipped · {reason}");
        try
        {
            if (settings.WorldManager is not LargeWorldManagerSettings ||
                settings.EnableBreakHandler != session.IsServer || settings.StepFrequency != 60 ||
                session.ExternalServices.TryGet<IVelocityLimitProvider>() is not {} stock)
            { Skip($"unsupported scene or missing limits ({settings.StepFrequency} Hz)"); return; }
            var peers=session.SessionComponents.Components;
            const string transport="Keen.VRage.Multiplayer.Transport.";
            string local=transport+"InProcess.InProcess"+side+"PeerTransportSessionComponent";
            var peer=peers?.SingleOrDefault(c=>c.Type?.FullName==local);
            if (!session.ExternalServices.Has<IInProcessClientProvider>() || peer?.Type==null)
            { Skip("missing local client provider or "+side+" peer"); return; }
            // SE2 registers an outbound transport on private servers too. Steam
            // creates a DummyGameSession for the actual non-joinable host.
            if(session.IsServer)
            {
                var host=session.ExternalServices.TryGet<IHostedGameSessionProvider>();
                if(host==null || !host.HostedGameSession.TryGetResult(out var game))
                { Skip("offline host unavailable"); return; }
                if(game is not DummyGameSession)
                { Skip("network host · "+game?.GetType().Name); return; }
            }
            if (stock.LinearVelocityLimit!=settings.LinearSpeedLimit ||
                stock.LinearVelocityLimitCharacter!=settings.CharacterSpeedLimit ||
                !(stock.LinearVelocityLimit>0 && stock.LinearVelocityLimitCharacter>0))
            { Skip($"scene/provider mismatch · {settings.LinearSpeedLimit}/{stock.LinearVelocityLimit} m/s"); return; }
            float limit=Math.Max(TrialSpeed,settings.LinearSpeedLimit);
            float eva=Math.Max(limit+10,settings.CharacterSpeedLimit);
            // The client builder receives its own server's initialized peer.
            // Require that exact world to have accepted the same limits.
            if(!session.IsServer)
            {
                if(peers!.Any(c=>c.Type?.FullName?.StartsWith(transport+"OutOfProcess.",StringComparison.Ordinal)==true))
                { Skip("network client"); return; }
                if(peer.Value.ObjectBuilder is not Component fromServer ||
                   fromServer.Entity?.Scene?.UserObject is not Session server ||
                   Read(server) is not {Server:true} cap || cap.Limit!=limit || cap.Eva!=eva)
                { Skip("no matching offline server limits"); return; }
            }
            var provider=new VelocityLimitProvider(eva,limit,stock.AngularVelocityLimit);
            applied.Add(provider,new(settings.LinearSpeedLimit,limit,eva,session.IsServer));
            session.ExternalServices.Set(typeof(IVelocityLimitProvider),provider);
            settings.LinearSpeedLimit=limit;
            settings.CharacterSpeedLimit=eva;
            Log.Write($"Orbit test {(session.IsServer?"server":"client")} · requested Havok {limit} m/s, EVA {eva} m/s");
        }
        catch(Exception failure) { Feature.HookFailed(typeof(FlightLimits),nameof(Configure),failure); }
    }
}
