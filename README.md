# RWoM: Aether Bastion

Tactical Aether fortification addon for **A RimWorld of Magic: Aetheric** (`huginn.rwom.aetherbastion`).

![Preview](About/Preview.png)

## Features
- **Aether Sluice Gate (`TM_AB_SluiceGate`)** — 1×1 manually switchable wall valve using `MapComponent_AetherFlow.RegisterExternalEmbrasureOpenProvider` (`Open = 82%`, `Closed = 0%`).
- **Aether Barrier Pylon (`TM_AB_BarrierPylon`)** — stabilizes local Aether density and gently scrubs Necrotic/Wild/Void impurities in a 5.9-cell radius. Toggle **Quarantine mode** to spend stored `RawMagicyte` and drain the zone into an anti-magic vacuum that silences hostile mages and grants `TM_AntimagicClarityHD` to ordinary defenders.
- **3 Impurity Traps**:
  - **Necrotic Miasma Mine (`TM_AB_TrapNecroticMine`)** — chills living raiders while mending friendly shamblers and undead.
  - **Wild Aether Discharger (`TM_AB_TrapWildDischarger`)** — EMP burst + Wild Surge + Aether Overload.
  - **Vacuum Cutter Trap (`TM_AB_TrapVacuumCutter`)** — instant anti-magic collapse + silence on hostile casters + Clarity for allies.

## Ecosystem Synergy
- Works natively with **Aether Flow** dynamic permeability (`AetherPermeabilityExtension`).
- Necrotic Mine heals vanilla Anomaly shamblers and modded undead registered via **RWoM Integrations** (e.g. *One with Death*).
- Fully save-safe; no hard dependencies beyond **Harmony** and **A RimWorld of Magic: Aetheric**.

## Screenshots
See `images/` for live RimWorld 1.7 captures.
