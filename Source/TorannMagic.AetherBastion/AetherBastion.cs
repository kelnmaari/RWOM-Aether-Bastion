using System;
using System.Collections.Generic;
using RimWorld;
using TorannMagic.AetherFlow;
using TorannMagic.Core;
using UnityEngine;
using Verse;

namespace TorannMagic.AetherBastion
{
    [StaticConstructorOnStartup]
    public static class AetherBastionStartup
    {
        private static bool subscribed;

        static AetherBastionStartup()
        {
            MapComponent_AetherFlow.RegisterExternalEmbrasureOpenProvider(QuerySluiceOpen);
            EnsureSubscribed();
        }

        public static void EnsureSubscribed()
        {
            if (subscribed) return;
            subscribed = true;
            RWoMEvents.AetherSilenceDetonated += OnSilenceDetonated;
        }

        private static bool? QuerySluiceOpen(Building b)
        {
            if (b is Building_AetherSluiceGate gate)
                return gate.IsOpen;
            return null;
        }

        private static void OnSilenceDetonated(AetherSilenceDetonatedEvent ev)
        {
            if (ev.Map == null) return;
            ThingDef pylonDef = DefDatabase<ThingDef>.GetNamedSilentFail("TM_AB_BarrierPylon");
            if (pylonDef == null) return;
            var pylons = ev.Map.listerThings.ThingsOfDef(pylonDef);
            for (int i = 0; i < pylons.Count; i++)
            {
                if (pylons[i] is Building_AetherBarrierPylon pylon && pylon.Spawned && !pylon.QuarantineMode)
                {
                    if (pylon.Position.DistanceToSquared(ev.Center) <= 100) // within 10 cells
                        pylon.TryInterceptSilence(ev.Map);
                }
            }
        }
    }

    /// <summary>
    /// Manually toggled 1x1 Aether sluice valve. Integrates directly with MapComponent_AetherFlow's
    /// dynamic embrasure provider: Open lets Aether &amp; miasma flow freely; Closed seals the cell.
    /// </summary>
    public class Building_AetherSluiceGate : Building
    {
        private bool isOpen = true;
        public bool IsOpen => isOpen;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref isOpen, "isOpen", true);
        }

        public void SetOpen(bool open)
        {
            if (isOpen == open) return;
            isOpen = open;
            if (Spawned && Map != null)
            {
                MapComponent_AetherFlow.For(Map)?.MarkRectDirty(this.OccupiedRect());
            }
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (var g in base.GetGizmos()) yield return g;
            yield return new Command_Toggle
            {
                defaultLabel = "TM_AB_SluiceToggleLabel".Translate(),
                defaultDesc = "TM_AB_SluiceToggleDesc".Translate(),
                icon = TexCommand.ToggleVent,
                isActive = () => isOpen,
                toggleAction = () => SetOpen(!isOpen)
            };
        }

        public override string GetInspectString()
        {
            string baseStr = base.GetInspectString();
            string state = (isOpen ? "TM_AB_SluiceOpen" : "TM_AB_SluiceClosed").Translate();
            return string.IsNullOrEmpty(baseStr) ? state : baseStr + "\n" + state;
        }
    }

    /// <summary>
    /// Stabilizes local Aether density and scrubs impurities in a 5.9-cell radius.
    /// Toggle Quarantine mode to drain the zone into an anti-magic pocket using stored Raw Magicyte fuel.
    /// </summary>
    public class Building_AetherBarrierPylon : Building
    {
        public const float Radius = 5.9f;
        private const int PulseTicks = 250; // ~4.1s
        private const int InterceptCooldownTicks = 120;
        private bool quarantineMode;
        private int lastInterceptTick = -1000;
        private CompRefuelable refuelable;

        public bool QuarantineMode => quarantineMode;

        public bool TryInterceptSilence(Map map)
        {
            if (quarantineMode || map == null) return false;
            int now = Find.TickManager?.TicksGame ?? 0;
            if (now - lastInterceptTick < InterceptCooldownTicks) return false;
            lastInterceptTick = now;

            var solver = MapComponent_AetherFlow.For(map)?.Solver;
            if (solver != null)
            {
                const float r = 3.5f;
                const float rSq = r * r;
                int rInt = Mathf.CeilToInt(r);
                for (int dx = -rInt; dx <= rInt; dx++)
                for (int dz = -rInt; dz <= rInt; dz++)
                {
                    if (dx * dx + dz * dz > rSq) continue;
                    IntVec3 c = new IntVec3(Position.x + dx, 0, Position.z + dz);
                    if (!c.InBounds(map) || !solver.InBounds(c.x, c.z)) continue;
                    int idx = solver.CellToIndex(c.x, c.z);
                    solver.ConsumeImpurityImmediate(idx, TMAetherImpurityRegistry.SlotVoidHaze, 0.18f);
                }
            }
            if (Spawned)
            {
                FleckMaker.ThrowDustPuffThick(Position.ToVector3Shifted(), map, 2.2f, new Color(0.35f, 0.72f, 1.0f, 0.75f));
                Messages.Message("TM_AB_PylonIntercepted".Translate(), this, MessageTypeDefOf.NeutralEvent, false);
            }
            return true;
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            refuelable = GetComp<CompRefuelable>();
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref quarantineMode, "quarantineMode", false);
        }

        public void SetQuarantineMode(bool active)
        {
            quarantineMode = active;
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Map == null) return;
            if ((Find.TickManager.TicksGame + thingIDNumber) % PulseTicks != 0) return;

            var flow = MapComponent_AetherFlow.For(Map);
            var solver = flow?.Solver;
            if (solver == null) return;

            if (quarantineMode && (refuelable == null || refuelable.HasFuel))
            {
                refuelable?.ConsumeFuel(0.25f);
                ApplyQuarantinePulse(solver);
            }
            else
            {
                ApplyStabilizePulse(solver);
            }
        }

        private void ApplyStabilizePulse(ViscousAetherSolver solver)
        {
            int rad = Mathf.CeilToInt(Radius);
            float radSq = Radius * Radius;
            for (int dx = -rad; dx <= rad; dx++)
            for (int dz = -rad; dz <= rad; dz++)
            {
                if (dx * dx + dz * dz > radSq) continue;
                IntVec3 c = new IntVec3(Position.x + dx, 0, Position.z + dz);
                if (!c.InBounds(Map) || !solver.InBounds(c.x, c.z)) continue;
                int idx = solver.CellToIndex(c.x, c.z);
                float d = solver.SampleIndex(idx).Density;
                if (d > 1.35f)
                    solver.AddDensityImmediate(idx, -Mathf.Min(0.10f, (d - 1.05f) * 0.35f));
                else if (d < 0.70f)
                    solver.AddDensityImmediate(idx, Mathf.Min(0.06f, (0.95f - d) * 0.25f));

                solver.ConsumeImpurityImmediate(idx, TMAetherImpurityRegistry.SlotNecrotic, 0.03f);
                solver.ConsumeImpurityImmediate(idx, TMAetherImpurityRegistry.SlotWildSurge, 0.03f);
                solver.ConsumeImpurityImmediate(idx, TMAetherImpurityRegistry.SlotVoidHaze, 0.03f);
            }
        }

        private void ApplyQuarantinePulse(ViscousAetherSolver solver)
        {
            int rad = Mathf.CeilToInt(4.5f);
            float radSq = 4.5f * 4.5f;
            for (int dx = -rad; dx <= rad; dx++)
            for (int dz = -rad; dz <= rad; dz++)
            {
                if (dx * dx + dz * dz > radSq) continue;
                IntVec3 c = new IntVec3(Position.x + dx, 0, Position.z + dz);
                if (!c.InBounds(Map) || !solver.InBounds(c.x, c.z)) continue;
                int idx = solver.CellToIndex(c.x, c.z);
                float d = solver.SampleIndex(idx).Density;
                if (d > 0.16f)
                    solver.AddDensityImmediate(idx, -Mathf.Min(0.35f, d - 0.16f));
            }

            HediffDef muteHd = DefDatabase<HediffDef>.GetNamedSilentFail("TM_AetherMuteHD");
            HediffDef clarityHd = DefDatabase<HediffDef>.GetNamedSilentFail("TM_AntimagicClarityHD");
            var pawns = Map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null || p.Dead || !p.Spawned || p.health?.hediffSet == null) continue;
                if (p.Position.DistanceToSquared(Position) > radSq) continue;
                if (p.HostileTo(this))
                {
                    if (muteHd != null && TM_Calc.IsMagicUser(p))
                        HealthUtility.AdjustSeverity(p, muteHd, 0.25f);

                    // Hard counter: Quarantine pylon disrupts hostile units standing in unstable Wild Surge currents.
                    if (solver.InBounds(p.Position.x, p.Position.z))
                    {
                        float wildStr = solver.SampleIndex(solver.CellToIndex(p.Position.x, p.Position.z)).Impurity1;
                        if (wildStr >= 0.15f)
                        {
                            p.stances?.stunner?.StunFor(40, this);
                            if (muteHd != null)
                                HealthUtility.AdjustSeverity(p, muteHd, 0.15f);
                        }
                    }
                }
                else if (clarityHd != null && AetherTacticalCombatUtility.IsNonGiftedPawn(p))
                {
                    HealthUtility.AdjustSeverity(p, clarityHd, 0.30f);
                }
            }
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (var g in base.GetGizmos()) yield return g;
            yield return new Command_Toggle
            {
                defaultLabel = "TM_AB_PylonQuarantineLabel".Translate(),
                defaultDesc = "TM_AB_PylonQuarantineDesc".Translate(),
                icon = TexCommand.DesirePower,
                isActive = () => quarantineMode,
                toggleAction = () => quarantineMode = !quarantineMode
            };
        }

        public override string GetInspectString()
        {
            string baseStr = base.GetInspectString();
            string mode = (quarantineMode ? "TM_AB_PylonModeQuarantine" : "TM_AB_PylonModeStabilize").Translate();
            return string.IsNullOrEmpty(baseStr) ? mode : baseStr + "\n" + mode;
        }
    }

    public enum BastionTrapKind
    {
        NecroticMine,
        WildDischarger,
        VacuumCutter
    }

    public class CompProperties_BastionTrap : CompProperties
    {
        public BastionTrapKind kind;
        public float radius = 2.6f;
        public float impurityAmount = 0.85f;
        public CompProperties_BastionTrap() => compClass = typeof(CompBastionTrap);
    }

    public class CompBastionTrap : ThingComp
    {
        public CompProperties_BastionTrap Props => (CompProperties_BastionTrap)props;

        public void Trigger(Map map, IntVec3 pos)
        {
            if (map == null || !pos.InBounds(map)) return;
            var flow = MapComponent_AetherFlow.For(map);
            var solver = flow?.Solver;
            float elemFire = 0f, elemFrost = 0f, elemLightning = 0f, elemGale = 0f;
            if (solver != null && solver.InBounds(pos.x, pos.z))
            {
                LocalAetherCellSample centerSample = solver.SampleIndex(solver.CellToIndex(pos.x, pos.z));
                int sFire = TMAetherImpurityRegistry.GetSlotIndex("TM_EA_Impurity_Fire");
                int sFrost = TMAetherImpurityRegistry.GetSlotIndex("TM_EA_Impurity_Frost");
                int sLightning = TMAetherImpurityRegistry.GetSlotIndex("TM_EA_Impurity_Lightning");
                int sGale = TMAetherImpurityRegistry.GetSlotIndex("TM_EA_Impurity_Gale");
                if (sFire >= 0) elemFire = centerSample.GetImpurity(sFire);
                if (sFrost >= 0) elemFrost = centerSample.GetImpurity(sFrost);
                if (sLightning >= 0) elemLightning = centerSample.GetImpurity(sLightning);
                if (sGale >= 0) elemGale = centerSample.GetImpurity(sGale);
            }

            float rad = Props.radius + (Props.kind == BastionTrapKind.NecroticMine && elemGale >= 0.15f ? 1.0f : 0f);
            float radSq = rad * rad;
            int rInt = Mathf.CeilToInt(rad);

            if (solver != null)
            {
                for (int dx = -rInt; dx <= rInt; dx++)
                for (int dz = -rInt; dz <= rInt; dz++)
                {
                    if (dx * dx + dz * dz > radSq) continue;
                    IntVec3 c = new IntVec3(pos.x + dx, 0, pos.z + dz);
                    if (!c.InBounds(map) || !solver.InBounds(c.x, c.z)) continue;
                    int idx = solver.CellToIndex(c.x, c.z);
                    float falloff = 1f - (Mathf.Sqrt(dx * dx + dz * dz) / (rad + 0.5f));
                    switch (Props.kind)
                    {
                        case BastionTrapKind.NecroticMine:
                            solver.AddImpurityImmediate(idx, TMAetherImpurityRegistry.SlotNecrotic, Props.impurityAmount * falloff);
                            break;
                        case BastionTrapKind.WildDischarger:
                            solver.AddImpurityImmediate(idx, TMAetherImpurityRegistry.SlotWildSurge, Props.impurityAmount * falloff);
                            solver.AddDensityImmediate(idx, 0.35f * falloff);
                            break;
                        case BastionTrapKind.VacuumCutter:
                            float d = solver.SampleIndex(idx).Density;
                            if (d > 0.08f) solver.AddDensityImmediate(idx, -(d - 0.08f));
                            break;
                    }
                }
            }

            HediffDef chillHd = DefDatabase<HediffDef>.GetNamedSilentFail("TM_AetherNecroticChillHD");
            HediffDef overloadHd = DefDatabase<HediffDef>.GetNamedSilentFail("TM_AetherOverloadHD");
            HediffDef muteHd = DefDatabase<HediffDef>.GetNamedSilentFail("TM_AetherMuteHD");
            HediffDef clarityHd = DefDatabase<HediffDef>.GetNamedSilentFail("TM_AntimagicClarityHD");

            var pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null || p.Dead || !p.Spawned || p.health?.hediffSet == null) continue;
                if (p.Position.DistanceToSquared(pos) > radSq) continue;
                switch (Props.kind)
                {
                    case BastionTrapKind.NecroticMine:
                        if (MapComponent_AetherFlow.IsNecroticAetherUndead(p))
                        {
                            var hediffs = p.health.hediffSet.hediffs;
                            for (int h = 0; h < hediffs.Count; h++)
                            {
                                if (hediffs[h] is Hediff_Injury hi && !hi.IsPermanent()) { hi.Heal(10f); break; }
                            }
                        }
                        else if (chillHd != null && !TM_Calc.IsNecromancer(p))
                        {
                            HealthUtility.AdjustSeverity(p, chillHd, 0.45f);
                        }
                        break;
                    case BastionTrapKind.WildDischarger:
                        if (p.HostileTo(parent))
                        {
                            float empDmg = elemLightning >= 0.15f ? 20f : 12f;
                            p.TakeDamage(new DamageInfo(DamageDefOf.EMP, empDmg, 0.5f, -1f, parent));
                            if (elemLightning >= 0.15f)
                                p.stances?.stunner?.StunFor(30, parent);
                            if (elemFire >= 0.15f)
                                p.TakeDamage(new DamageInfo(DamageDefOf.Burn, 6f, 0.2f, -1f, parent));
                            if (overloadHd != null) HealthUtility.AdjustSeverity(p, overloadHd, 0.40f);
                        }
                        break;
                    case BastionTrapKind.VacuumCutter:
                        if (p.HostileTo(parent))
                        {
                            if (muteHd != null) HealthUtility.AdjustSeverity(p, muteHd, 0.55f);
                            if (elemFrost >= 0.15f)
                                p.stances?.stunner?.StunFor(25, parent);
                        }
                        else if (clarityHd != null && AetherTacticalCombatUtility.IsNonGiftedPawn(p))
                        {
                            HealthUtility.AdjustSeverity(p, clarityHd, 0.50f);
                        }
                        break;
                }
            }
            FleckMaker.ThrowDustPuffThick(pos.ToVector3Shifted(), map, rad * 0.9f, Props.kind switch
            {
                BastionTrapKind.NecroticMine => new Color(0.22f, 0.90f, 0.30f, 0.7f),
                BastionTrapKind.WildDischarger => new Color(0.75f, 0.25f, 0.95f, 0.7f),
                _ => new Color(0.25f, 0.45f, 0.90f, 0.7f)
            });
        }
    }

    public class Building_AetherTrap : Building_Trap
    {
        protected override void SpringSub(Pawn p)
        {
            Map map = Map;
            IntVec3 pos = Position;
            var comp = GetComp<CompBastionTrap>();
            comp?.Trigger(map, pos);
            if (!Destroyed) Destroy(DestroyMode.Deconstruct);
        }
    }
}
