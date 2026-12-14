// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using UnityEngine;

// Plan 2311 slice A (ADR-020): the members TacLifeSupport.dll and BackgroundResources.dll bind to that the stand-ins lacked (the load census: 36
// methods and 74 references failed). Each shape is the mod's own (docs/analysis-tools/modsigs on the two DLLs: field or property, static, exact types).
// Behaviour follows the modder reference where a mod relies on it; where nothing here simulates or draws the member it is inert, marked [H].
// Members of classes that were not partial are declared in their own files (Internal.cs, StockParts.cs, Toolbar.cs, Converters.cs, ...); this file
// holds the rest.

public static partial class GameEvents
{
    /// <summary>Plan 2311: a crew member gets out of a part (a life-support controller listens). Nothing fires it here [H].</summary>
    public static EventData<FromToAction<Part, Part>> onCrewOnEva = new EventData<FromToAction<Part, Part>>("onCrewOnEva");

    /// <summary>Plan 2311: the active vessel changes (a controller follows it). Nothing fires it here [H].</summary>
    public static EventData<Vessel, Vessel> onVesselSwitching = new EventData<Vessel, Vessel>("onVesselSwitching");

    /// <summary>Plan 2311: the active vessel changes to one that is not loaded. Nothing fires it here [H].</summary>
    public static EventData<Vessel, Vessel> onVesselSwitchingToUnloaded = new EventData<Vessel, Vessel>("onVesselSwitchingToUnloaded");

    /// <summary>Plan 2311: a vessel is removed from the game. Nothing fires it here [H].</summary>
    public static EventData<ProtoVessel> onVesselTerminated = new EventData<ProtoVessel>("onVesselTerminated");
}

public partial class GameDatabase
{
    /// <summary>
    /// Plan 2311: the folder a plug-in keeps its data in, as the install's root is given here (the same root <c>root</c> is taken from) [P].
    /// </summary>
    public string PluginDataFolder => Periapsis.ModHost.Native.Game.ModWriteOverlay.ModsRootOr(Periapsis.ModHost.Native.Game.GameHooks.InstallRoot) ?? "";
}

public partial class Kerbal
{
    /// <summary>Plan 2311: the crew member's name as the kerbal shows it (the host keeps the proto member's name here).</summary>
    public string crewMemberName = "";

    /// <summary>Plan 2311: the roster status of the kerbal in the scene (a mod reads it to tell a missing or dead kerbal from the crew).</summary>
    public ProtoCrewMember.RosterStatus rosterStatus = ProtoCrewMember.RosterStatus.Available;

    /// <summary>Plan 2311: the helmet's model, parented under the head. Null: no helmet is built [H].</summary>
    public Transform helmetTransform;

    /// <summary>Plan 2311: the kerbal's animators. None are built here, so none [H].</summary>
    public Animator[] Animators => Array.Empty<Animator>();

    /// <summary>Plan 2311: the portrait's visibility is not drawn here [H].</summary>
    public void SetVisibleInPortrait(bool visible)
    {
    }

    /// <summary>Plan 2311: the helmet is not drawn here [H].</summary>
    public void ShowHelmet(bool show)
    {
    }
}

public partial class KerbalEVA
{
    /// <summary>Plan 2311: the EVA lamp's state. The walk is the sim's, so the lamp draws nothing here [H].</summary>
    public bool lampOn;
}

public partial class InternalModel
{
    /// <summary>Plan 2311: the interior is built for the part it belongs to (no interior is drawn: the part is recorded only) [H].</summary>
    public void Initialize(Part owner) => part = owner;

    /// <summary>Plan 2311: no crew is put in the seats of an interior no head draws [H].</summary>
    public void SpawnCrew()
    {
    }
}

public partial class InternalSeat
{
    /// <summary>Plan 2311: whether a seat's crew may wear a helmet. Read by no head [H].</summary>
    public bool allowCrewHelmet;
}

public partial class ProtoCrewMember
{
    /// <summary>Plan 2311: the seconds left before a missing member comes back (the respawn rule's clock) [H: the stock field is not read].</summary>
    public double respawnTime;

    /// <summary>Plan 2311: the member is dead (the status a mod reads; the sim's own loss rule is applied by the host afterwards).</summary>
    public void Die() => rosterStatus = RosterStatus.Dead;

    /// <summary>Plan 2311: the member is missing and comes back after <paramref name="seconds"/>.</summary>
    public void StartRespawnPeriod(double seconds)
    {
        rosterStatus = RosterStatus.Missing;
        respawnTime = seconds;
    }

    /// <summary>Plan 2311: a trait's experience effects are not applied here [H].</summary>
    public void RegisterExperienceTraits(Part part)
    {
    }

    /// <summary>Plan 2311: a trait's experience effects are not applied here [H].</summary>
    public void UnregisterExperienceTraits(Part part)
    {
    }
}

public partial class KerbalRoster
{
    /// <summary>Plan 2311: the member of that name, or null when the roster has none.</summary>
    public ProtoCrewMember this[string name]
    {
        get
        {
            foreach (var c in _crew)
                if (c.name == name)
                    return c;
            return null;
        }
    }

    /// <summary>Plan 2311: whether a member of that name is on the roster.</summary>
    public bool Exists(string name) => this[name] != null;

    /// <summary>Plan 2311: the members of a kind with one of the statuses; no statuses means every status.</summary>
    public IEnumerable<ProtoCrewMember> Kerbals(ProtoCrewMember.KerbalType type, params ProtoCrewMember.RosterStatus[] statuses)
    {
        foreach (var c in _crew)
            if (c.type == type && (statuses == null || statuses.Length == 0 || Array.IndexOf(statuses, c.rosterStatus) >= 0))
                yield return c;
    }
}

public partial class ProtoVessel
{
    /// <summary>Plan 2311: the number of parts with crew. Kept by no code yet [H].</summary>
    public int crewedParts;

    /// <summary>Plan 2311: the vessel's id, the one its live vessel has.</summary>
    public Guid vesselID;
}

public partial class ProtoPartSnapshot
{
    /// <summary>Plan 2311: the craft the part belongs to (zero: none).</summary>
    public uint craftID;

    /// <summary>Plan 2311: the part's temperature when saved (kelvin); not read by the host [H].</summary>
    public double temperature;

    /// <summary>Plan 2311: the part's prefab, from its definition.</summary>
    public Part partPrefab => partInfo?.partPrefab;
}

public partial class ProtoPartResourceSnapshot
{
    /// <summary>Plan 2311: writes the resource's saved form (name, amount, maximum, flow state) to a RESOURCE node.</summary>
    public void Save(ConfigNode node)
    {
        node.AddValue("name", resourceName);
        node.AddValue("amount", amount);
        node.AddValue("maxAmount", maxAmount);
        node.AddValue("flowState", flowState);
    }
}

public partial class GameParameters
{
    public partial class DifficultyParams
    {
        /// <summary>Plan 2311: whether a missing crew member comes back later rather than being lost for good (the normal preset's value [P]).</summary>
        public bool MissingCrewsRespawn = true;
    }
}

public partial class Vessel
{
    /// <summary>
    /// Plan 2311/2312: the number of parts with crew. The host keeps it (<c>NativeModuleProvider.RefreshCrewedParts</c>, once a step): TAC's life
    /// support reads it as a field and consumes nothing for a vessel with no crewed part.
    /// </summary>
    public int crewedParts;

    /// <summary>Plan 2311: the resource sets are rebuilt by the host when they are read; nothing to do here.</summary>
    public void UpdateResourceSets()
    {
    }

    /// <summary>
    /// Plan 2311: a request from one part through the existing request path (<see cref="Part.RequestResource(int, double, ResourceFlowMode)"/>). The bool
    /// is read as the flow mode: true is the whole vessel's tanks, false the part's own [H].
    /// </summary>
    public double RequestResource(Part part, int resourceID, double demand, bool allVessel) =>
        part == null ? 0.0 : part.RequestResource(resourceID, demand, allVessel ? ResourceFlowMode.ALL_VESSEL : ResourceFlowMode.NO_FLOW);
}

public partial class PartSet
{
    /// <summary>Plan 2311: a request from one part of the set, as <see cref="Vessel.RequestResource(Part, int, double, bool)"/> [H].</summary>
    public double RequestResource(Part part, int resourceID, double demand, bool allVessel) =>
        part == null ? 0.0 : part.RequestResource(resourceID, demand, allVessel ? ResourceFlowMode.ALL_VESSEL : ResourceFlowMode.NO_FLOW);
}

public partial class Part
{
    /// <summary>Plan 2311: whether the part is in the water (its vessel is splashed).</summary>
    public bool Splashed => vessel != null && vessel.Splashed;

    /// <summary>Plan 2311: the resources are set up when the part is built; the stand-in keeps them as they are, so nothing to do [H].</summary>
    public void SetupResources()
    {
    }

    /// <summary>Plan 2311: no interior is built (see <see cref="InternalModel"/>) [H].</summary>
    public void CreateInternalModel()
    {
    }
}

public partial class PartResourceList
{
    /// <summary>Plan 2311: removes the resource of that name; false when the list has none.</summary>
    public bool Remove(string name) => name != null && dict.Remove(name.GetHashCode());

    /// <summary>Plan 2311: the list is always valid in the stand-in.</summary>
    public bool IsValid => true;
}

public partial class ScreenMessages
{
    /// <summary>Plan 2311: the screen's message anchors. None is drawn by the stand-in [H].</summary>
    public RectTransform upperCenter;

    public RectTransform upperLeft;

    public RectTransform upperRight;

    public RectTransform lowerCenter;
}

/// <summary>Plan 2311: a screen message's text component (the stock class derives from a component; the text is the one field a mod writes).</summary>
public partial class ScreenMessagesText : MonoBehaviour
{
}

public partial class CelestialBody
{
    /// <summary>Plan 2311: the atmosphere's radius factor (the stock value is not read; the stand-in has no atmosphere model here [H]).</summary>
    public double radiusAtmoFactor;

    /// <summary>
    /// Plan 2311 [H]: the solar flux at a distance from the sun, as the inverse square of the distance (one over distance squared). No install value is
    /// read for the home orbit; a caller that needs the flux at the home orbit scales it.
    /// </summary>
    public double GetSolarPowerFactor(double distance) => distance > 0 ? 1.0 / (distance * distance) : 0.0;
}

public partial class ModuleDeployablePart
{
    /// <summary>Plan 2311: whether the part's deployment uses its curve. Read by the stand-in's deploy model only [H].</summary>
    public bool useCurve;
}

public partial class ModuleDeployableSolarPanel
{
    /// <summary>Plan 2311: the output of the panel against its distance from the sun. The stand-in's panel output is the sim's [H].</summary>
    public FloatCurve powerCurve = new FloatCurve();

    /// <summary>Plan 2311: the panel's efficiency against temperature. The stand-in's panel output is the sim's [H].</summary>
    public FloatCurve temperatureEfficCurve = new FloatCurve();
}

public partial class BaseConverter
{
    /// <summary>Plan 2311 [H]: the converter's recipe in units per second. The host runs the recipe's own maths (<c>PrepareRecipe</c>); nothing is changed here.</summary>
    public void ConvertRecipeToUnits(ConversionRecipe recipe)
    {
    }
}

public partial class ModuleResourceConverter
{
    /// <summary>Plan 2311: whether the converter's ratios are per unit of mass. Read by no code of ours yet [H].</summary>
    public bool ConvertByMass;
}

/// <summary>Plan 2311 [H]: a resource broker: the object a converter asks for the vessel's resources. The host's converters take them through the part, so this holds nothing.</summary>
public interface IResourceBroker
{
}

/// <summary>Plan 2311 [H]: the stock broker, with nothing behind it (see <see cref="IResourceBroker"/>).</summary>
public class ResourceBroker : IResourceBroker
{
    public ResourceBroker()
    {
    }
}

/// <summary>Plan 2311 [H]: a converter over a broker. Its recipe is the converter module's (<c>ModuleResourceConverter</c>); this keeps the broker it was given.</summary>
public class ResourceConverter
{
    public ResourceConverter(IResourceBroker broker) => Broker = broker;

    public IResourceBroker Broker { get; }
}

/// <summary>
/// Plan 2311: a part module that consumes resources. A module that implements it lists what it uses each tick (a life-support controller lists its
/// food, water, oxygen and charge). Nothing reads the list yet [H].
/// </summary>
public interface IResourceConsumer
{
    List<PartResourceDefinition> GetConsumedResources();
}

namespace KSP.UI
{
    public partial class BaseCrewAssignmentDialog
    {
        /// <summary>Plan 2311: the crew manifest of the craft the dialog shows. None is open in the stand-in, so the manifest is empty [H].</summary>
        public VesselCrewManifest GetManifest(bool includeAll) => new VesselCrewManifest();
    }
}

public partial class VesselCrewManifest
{
    /// <summary>Plan 2311: the parts that can take crew. Plan 2360: the parts of the manifest with a seat (the host fills the editor craft's).</summary>
    public List<PartCrewManifest> GetCrewableParts() => PartManifests.FindAll(m => m != null && m.PeriapsisSeats > 0);
}

public partial class PartCrewManifest
{
    /// <summary>Plan 2311: the crew in the part's seats. Plan 2360: what the host assigned (the editor craft's default crew), one entry per seat, null for empty.</summary>
    public ProtoCrewMember[] GetPartCrew() => PeriapsisCrew ?? Array.Empty<ProtoCrewMember>();

    /// <summary>Plan 2360: the part's seats (its config's CrewCapacity).</summary>
    public int PeriapsisSeats { get; set; }

    /// <summary>Plan 2360: the crew in its seats, or null for none.</summary>
    public ProtoCrewMember[] PeriapsisCrew { get; set; }
}

public partial class DictionaryValueList<TKey, TValue>
{
    /// <summary>Plan 2311: whether the list has the key.</summary>
    public bool ContainsKey(TKey key) => _map.ContainsKey(key);
}

namespace UniLinq
{
    public static partial class Enumerable
    {
        /// <summary>Plan 2311: the elements of an untyped sequence as a typed one (the operator the game's copy carries).</summary>
        public static System.Collections.Generic.IEnumerable<TResult> Cast<TResult>(System.Collections.IEnumerable source) =>
            System.Linq.Enumerable.Cast<TResult>(source);
    }
}

namespace FinePrint.Utilities
{
    public static partial class StringUtilities
    {
        /// <summary>Plan 2311: the short form of a kerbal's name, its first word.</summary>
        public static string ShortKerbalName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return "";
            var space = name.IndexOf(' ');
            return space < 0 ? name : name.Substring(0, space);
        }
    }
}

namespace Contracts.Templates
{
    /// <summary>Plan 2311: the contract template that recovers an asset. Type only: no contract is generated by the stand-in [H].</summary>
    public class RecoverAsset
    {
    }
}

namespace KSP.UI.Screens
{
    public partial class ApplicationLauncherButton
    {
        /// <summary>Plan 2311: the scenes the button shows in (the stored <see cref="Scenes"/>).</summary>
        public ApplicationLauncher.AppScenes VisibleInScenes
        {
            get => Scenes;
            set => Scenes = value;
        }
    }

    public partial class ApplicationLauncher
    {
        /// <summary>Plan 2311: whether the button is in the toolbar; <paramref name="visible"/> is whether it shows in the current scene.</summary>
        public bool Contains(ApplicationLauncherButton button, out bool visible)
        {
            visible = DetermineVisibility(button);
            return button != null && _buttons.Contains(button);
        }

        /// <summary>Plan 2311: whether the button shows in the current scene, by its scenes.</summary>
        public bool DetermineVisibility(ApplicationLauncherButton button) => button != null && ShownInScene(button.Scenes, HighLogic.LoadedScene);
    }
}
