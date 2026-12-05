#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Motherboards;
using Assets.Scripts.UI;
using Assets.Scripts.UI.ImGuiUi;
using Assets.Scripts.Util;
using Hardwired.Networks;
using Hardwired.Objects.Electrical;
using Hardwired.Patches;
using Hardwired.Simulation.Electrical;
using LaunchPadBooster.Utils;
using LibConstruct;
using UnityEngine;

namespace Hardwired.Prefabs.JunctionBox
{
    public class ElectricalBoxTransformerCoil : SmallGrid, IPlacementBoardStructure, IPatchOnLoad
    {
        public PlacementBoard? Board { get; set;}
        public PlacementBoard.BoardCell[] BoardCells { get; set; } = Array.Empty<PlacementBoard.BoardCell>();

        /// <summary>
        /// In same order as interactables (neutral, line1, line2, line3)
        /// </summary>
        public List<Transform> TerminalBasePositions = new();

        private ElectricalBoxTransformer? _transformer;
        public ElectricalBoxTransformer Transformer => _transformer ??= GetComponent<ElectricalBoxTransformer>();

        public override PassiveTooltip GetPassiveTooltip(Collider hitCollider)
        {
            Transformer.BuildPassiveToolTip(Tooltip.ToolTipStringBuilder);

            return new PassiveTooltip()
            {
                Title = "JunctionBoxTransformerCoil",
                Extended = Tooltip.ToolTipStringBuilder.ToString(),
            };
        }

        public override ThingSaveData SerializeSave()
        {
            var saveData = new ElectricalBoxTerminalBlockSaveData();
            var baseData = saveData as ThingSaveData;
            InitialiseSaveData(ref baseData);
            return saveData;
        }

        protected override void InitialiseSaveData(ref ThingSaveData baseData)
        {
            base.InitialiseSaveData(ref baseData);

            if (baseData is not ElectricalBoxTerminalBlockSaveData saveData)
            {
                return;
            }

            saveData.Board = BoardStructureHooks.SerializeSave(this);
        }

        public override void DeserializeSave(ThingSaveData baseData)
        {
            base.DeserializeSave(baseData);

            if (baseData is not ElectricalBoxTerminalBlockSaveData saveData)
            {
                return;
            }

            BoardStructureHooks.DeserializeSave(this, saveData.Board);
        }

        public override DelayedActionInstance InteractWith(Interactable interactable, Interaction interaction, bool doAction = true)
        {
            CableSpan.ConductorType? conductorType = interactable.Action switch
            {
                // Side "A"
                InteractableType.Button2 => CableSpan.ConductorType.Line1,
                InteractableType.Button3 => CableSpan.ConductorType.Neutral,
                InteractableType.Button4 => CableSpan.ConductorType.Line2,

                // Side "B"
                InteractableType.Button6 => CableSpan.ConductorType.Line1,
                InteractableType.Button7 => CableSpan.ConductorType.Neutral,
                InteractableType.Button8 => CableSpan.ConductorType.Line2,
                _ => null
            };

            if (conductorType != null && Board?.PrimaryHost is ElectricalBox junctionBox)
            {
                return junctionBox.InteractWithTerminal(interactable, conductorType.Value, doAction);
            }

            var returnValue = base.InteractWith(interactable, interaction, doAction);
            returnValue.ExtendedMessage = $"Interactable.Action = {interactable.Action}\nBoard = {Board?.GetHashCode()}\nBoard.PrimaryHost = {Board?.PrimaryHost?.GetHashCode()}";

            return returnValue;
        }

        public override void UpdateStateVisualizer(bool visualOnly = false)
        {
            base.UpdateStateVisualizer(visualOnly);

            foreach (var interactable in Interactables)
            {
                interactable.CacheBounds();
            }
        }

        public override void Awake()
        {
            base.Awake();

            BoardStructureHooks.Awake(this);
        }

        public override CanConstructInfo CanConstruct()
        {
            return BoardStructureHooks.CanConstruct(this);
        }

        public override void OnDeregistered()
        {
            base.OnDeregistered();
            BoardStructureHooks.OnDeregistered(this);
        }

        public override void SerializeOnJoin(RocketBinaryWriter writer)
        {
            base.SerializeOnJoin(writer);
            BoardStructureHooks.SerializeOnJoin(writer, this);
        }

        public override void DeserializeOnJoin(RocketBinaryReader reader)
        {
            base.DeserializeOnJoin(reader);
            BoardStructureHooks.DeserializeOnJoin(reader, this);
        }

        public void PatchOnLoad()
        {
            this.ReplaceMaterialWithColor(PaintableMaterial, ColorType.Black);
            this.SetExitTool(PrefabNames.Drill);
        }
    }
}