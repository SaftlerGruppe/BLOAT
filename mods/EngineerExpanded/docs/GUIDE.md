# EngineerExpanded — Engineer's Troubleshooting & Field Guide

Welcome aboard, Engineer. Electrical systems in **EngineerExpanded** don't run on magic health bars anymore—they behave like real (school-level) marine electronics. Keep your head cool, follow the order of operations, and respect live voltage.

---

## 1. The 5-Step Standard Workflow

Whenever a device acts up or shows an alert on the Status Monitor:

1. **Observe Before Opening**
   - Listen for clicks, hums, or wet hissing; watch for flickering lights, sparks, or smoke.
   - Check the **Status Monitor** color to locate which device needs attention.
2. **Isolate Power (Breaker First!)**
   - Flip the device's **Local Breaker OFF** before touching internals whenever possible.
   - *In an emergency:* You can work live, especially with an **Insulated Screwdriver (VDE)** and dry feet—but **never** use Steel Wool or a Soldering Iron on a live circuit.
3. **Open the Housing**
   - Interact with the Junction Box: the **Maintenance** window opens beside the power display. Drag a **Screwdriver** from your inventory onto it to unscrew the cover.
   - Visually inspect for obvious issues first (standing water, scorched wires, a blown fuse): each shows as a card.
4. **Diagnose with the Multimeter**
   - While you carry a **Multimeter**, the power display shows voltage, resistance, leakage, temperature and the fuse lights. It also brings smaller faults onto the cards, the more so the higher your Electrical skill.
   - Every tool and part is used the same way: drag it from your inventory onto the Maintenance window, or onto the card of the fault you mean.
5. **Repair in Order, Re-Energize & Close**
   - Always **dry moisture before cleaning corrosion or inserting a new fuse**.
   - Flip the **Breaker ON**, verify healthy readings, and **close the housing** (drag the Screwdriver onto the cover indicator) so splashes and crewmates stay safe.

---

## 2. Golden Rules of Electrical Safety

- **Respect the Breaker:** Turning the local breaker OFF makes every repair 100% shock-free. Warn the Captain/crew if you are temporarily taking pumps, reactor, or nav power offline.
- **Water + Live Power = Disaster:** Standing in water bypasses most suit insulation. Isolate the breaker first in flooded compartments.
- **Insulated Screwdriver (VDE):** Dramatically lowers shock risk when you have to open or tighten a live box in combat.
- **Never Scrub Live Contacts:** **Steel Wool** is conductive metal—touching live terminals with it causes an instant short circuit and electric shock.
- **Never Solder Live:** Using a **Soldering Iron** on a powered device creates an arc flash, burns you, blows the fuse, and can fry nearby components.
- **Always Close the Housing:** An open box is an exposed hazard—small leaks flood it immediately, and while it is live it shocks anyone wading through water within a few steps of it.

---

## 3. Multimeter Reference (School-Level Guide)

You don't need an engineering degree—just read what the electricity is doing:

| Reading | Normal | Abnormal | What It Means in Plain English | Likely Fault |
| :--- | :--- | :--- | :--- | :--- |
| **Voltage** | Steady (`~100%`) | Jumping / Dropping / Ripple | Power isn't arriving smoothly—either a connection is bouncing loose or voltage isn't being smoothed out. | **Loose Terminal / Cold Solder** *(jumpy)* or **Failed Capacitor** *(ripple)* |
| **Continuity** | Closed (`OK`) | `OL` (Open) or `BYPASSED` | `OL` means the circuit path is broken (fuse did its job and sacrificed itself). `BYPASSED` means someone jammed a wire across it. | **Blown Fuse** (`OL`) or **Copper Wire Jury-Rig** (`BYPASSED`) |
| **Resistance** | Low (`< 1 Ω`) | High (`5–60+ Ω`) | Rust and grime on metal contacts act like a bottleneck—electricity has to squeeze through, wasting power and creating heat. | **Corroded Contacts** |
| **Insulation** | `0 mA` Leakage | Leakage (`> 0 mA`) / Fault | Electricity is escaping where it shouldn't go—either through water inside the box or through melted wire coating. | **Internal Moisture** or **Scorched Insulation** |
| **Temperature** | Normal (`35–55 °C`) | Hot (`80–120+ °C`) | High resistance or heavy overload is turning electricity into dangerous heat. If ignored, wires will scorch and catch fire. | **Corroded Contacts**, **Overload**, or **Scorched Insulation** |

Junction Boxes, the only devices the mod covers so far, have no control board, so there is no control-signal reading.

---

## 4. Repair Recipes & Emergency Triage

| Fault | Proper Repair *(Breaker OFF)* | Emergency Triage *(Under Fire)* | Watch Out For |
| :--- | :--- | :--- | :--- |
| **Internal Moisture** | Apply **Compressed Air / Drying Spray** until leakage drops to `0 mA`. | *None—must be dried before powering on.* | Powering on while wet blows fresh fuses immediately! |
| **Corroded Contacts** | Scrub terminals with **Steel Wool** until resistance is `< 1 Ω`. | Device still runs (hot/dim) until you get a quiet moment. | Scrubbing wet contacts makes corrosion return quickly; scrubbing live causes shorts! |
| **Blown Fuse** | Fix moisture/cause first, then insert a new **Fuse**. | Bridge the holder with **Copper Wire** for instant power. | **Copper Wire** removes surge protection—replace it with a real Fuse ASAP! |
| **Loose Terminal / Cold Solder** | Tighten with **Screwdriver**, or reflow stubborn solder joints with **Soldering Iron**. | Quick tighten with **Screwdriver**. | Soldering live causes arc flash & component damage. |
| **Failed Capacitor** | Desolder and replace with a new **Capacitor** using **Soldering Iron**. | *None—device keeps running with unstable/noisy output.* | Power off before soldering. |
| **Scorched Insulation** | Replace damaged wiring with **Copper Wire**. | Wrap immediately with **Electrical Tape**. | **Electrical Tape** degrades under heavy load—rewire properly at the next break. |

---

## 5. Status Monitor Colors & Fault Cascades

### Status Monitor Colors
- **Green:** Healthy (or Fine-Tuned). No action needed.
- **Yellow:** Advisory—device still works, but has an open housing, minor wear, or a **provisional jury-rig** (Copper Wire bypass / Electrical Tape). Schedule proper maintenance.
- **Orange:** Degraded—active malfunction causing power loss, ripple, flickering, or overheating.
- **Red:** Critical—device is offline (breaker off or blown fuse) or at acute risk of electrical fire.

*(The Status Monitor deliberately tells you **where** the problem is, not **what** it is—bring your Multimeter!)*

### Classic Fault Cascades to Prevent
- **The Flood Cascade:** *Sustained Flooding → Internal Moisture → Corroded Contacts → High Resistance & Heat → Scorched Insulation → **Electrical Fire***
- **The Shortcut Trap:** *Blown Fuse → Copper Wire Bypass (no surge protection) → Next Reactor Spike → **Fried Capacitor / Control Board + Fire***
