#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.Localization2;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Motherboards;
using Assets.Scripts.Objects.Pipes;
using Assets.Scripts.UI.ImGuiUi;
using Assets.Scripts.Util;
using Hardwired.Networks;
using Hardwired.Objects;
using Hardwired.Objects.Electrical;
using Hardwired.Patches;
using Hardwired.Simulation.Electrical;
using Hardwired.Simulation.Electrical.Elements;
using Hardwired.Utility;
using LaunchPadBooster.Utils;
using LibConstruct;
using UnityEngine;

namespace Hardwired.Prefabs.JunctionBox
{
    public class ElectricalBox : Cable, IGridMergeable, IPlacementBoardHost, IPseudoNetworkMember<ElectricalBox>, IPatchOnLoad, IHardwiredElectricalComponentHost
    {
        private static List<WeakReference<ElectricalBox>> _allJunctionBoxes = new();
        private BoardRef<ElectricalBoxBoard>? _board;
        private HardwiredCable? _hardwiredCableComponent;
        private List<Connection> _boardConnections = new();
        private Interactable? _creatingWireStartTeriminal;

        public static readonly PseudoNetworkType<ElectricalBox> PseudoNetworkType = new();

        public Transform? BoardOrigin;

        public ElectricalBoxBoard? Board => _board?.Board;

        public List<BoxCollider> BoardColliders = new();

        public HardwiredCable HardwiredCableComponent => _hardwiredCableComponent ??= GetComponent<HardwiredCable>()
            ?? throw new InvalidOperationException("JunctionBox must have a HardiwredCable component attached.");

        IEnumerable<Connection> IPseudoNetworkMember<ElectricalBox>.Connections
        {
            get
            {
                foreach (var openEnd in this.OpenEnds)
                {
                    if (openEnd.ConnectionType == 0 || openEnd.ConnectionType == PseudoNetworkType.ConnectionType)
                    {
                        yield return openEnd;
                    }
                }
            }
        }

        public PseudoNetwork<ElectricalBox> Network { get; } = PseudoNetworkType.Join();

        CanConstructInfo IGridMergeable.CanReplace(Assets.Scripts.Objects.MultiConstructor constructor, Item inactiveHandItem)
        {
            Grid3[] array = (Grid3[])GridBounds.GetLocalSmallGrid(base.ThingTransformPosition, base.ThingTransformRotation);
            foreach (Grid3 localGrid in array)
            {
                Thing thing = SmallCell.Get<Thing>(localGrid);
                if (thing != null)
                {
                    return CanConstructInfo.InvalidPlacement(GameStrings.PlacementBlockedByStructure.AsString(thing.DisplayName));
                }
            }

            return CanConstructInfo.ValidPlacement;
        }

        bool IGridMergeable.WillMergeWhenPlaced() => false;

        public override ThingSaveData SerializeSave()
        {
            var saveData = new ElectricalBoxSaveData();
            var baseData = saveData as ThingSaveData;
            InitialiseSaveData(ref baseData);
            return saveData;
        }

        protected override void InitialiseSaveData(ref ThingSaveData baseData)
        {
            base.InitialiseSaveData(ref baseData);

            if (baseData is not ElectricalBoxSaveData saveData)
            {
                return;
            }

            saveData.Board = BoardHostHooks.SerializeBoard(this, Board);

            saveData.Connections.AddRange(_connections.Select(connection => new ElectricalBoxConnectionSaveData
            {
                FromReferenceId = connection.from.Parent.ReferenceId,
                FromInteraction = connection.from.Action,
                ToReferenceId = connection.to.Parent.ReferenceId,
                ToInteraction = connection.to.Action,
            }));
        }

        public override void DeserializeSave(ThingSaveData baseData)
        {
            base.DeserializeSave(baseData);

            if (baseData is not ElectricalBoxSaveData saveData)
            {
                return;
            }

            BoardHostHooks.DeserializeBoard(this, saveData.Board, out _board, BoardOrigin);

            foreach (var connection in saveData.Connections)
            {
                var fromParent = Referencable.Find(connection.FromReferenceId) as Structure;
                var fromInteraction = fromParent?.Interactables.FirstOrDefault(interaction => interaction.Action == connection.FromInteraction);
                var toParent = Referencable.Find(connection.ToReferenceId) as Structure;
                var toInteraction = toParent?.Interactables.FirstOrDefault(interaction => interaction.Action == connection.ToInteraction);

                if (fromInteraction != null && toInteraction != null)
                {
                    AddConnection(fromInteraction, toInteraction);
                }
            }
        }

        public override void OnFinishedLoad()
        {
            base.OnFinishedLoad();
            BoardHostHooks.OnFinishedLoadBoard(this, ref _board, BoardOrigin);
        }

        public override void OnRegistered(Cell cell)
        {
            base.OnRegistered(cell);
            BoardHostHooks.OnRegisteredBoard(this, ref _board, BoardOrigin);
            PseudoNetworkType.RebuildNetworkCreate(this);

            _allJunctionBoxes.Add(new WeakReference<ElectricalBox>(this));
        }

        public override void OnDeregistered()
        {
            base.OnDeregistered();
            PseudoNetworkType.RebuildNetworkDestroy(this);

            _allJunctionBoxes.RemoveAll(wr => wr.TryGetTarget(out var junctionBox) && junctionBox == this);
        }

        public override void OnDestroy()
        {
            base.OnDestroy();
            BoardHostHooks.OnDestroyedBoard(this, _board);
        }

        public override void SerializeOnJoin(RocketBinaryWriter writer)
        {
            base.SerializeOnJoin(writer);
            BoardHostHooks.SerializeBoardOnJoin(writer, this, Board);
        }

        public override void DeserializeOnJoin(RocketBinaryReader reader)
        {
            base.DeserializeOnJoin(reader);
            BoardHostHooks.DeserializeBoardOnJoin(reader, this, out _board, BoardOrigin);
        }

        public override PassiveTooltip GetPassiveTooltip(Collider hitCollider)
        {
            if (hitCollider is not BoxCollider boxCollider || !BoardColliders.Contains(boxCollider))
            {
                return base.GetPassiveTooltip(hitCollider);
            }

            StringBuilder cableInfo = new();
            HardwiredCableComponent.BuildPassiveToolTip(cableInfo);

            return new PassiveTooltip
            {
                Title = DisplayName,
                Extended = $"Cable: {cableInfo}"
            };
        }

        public IEnumerable<BoxCollider> CollidersForBoard(PlacementBoard board)
        {
            if (board == Board)
            {
                return BoardColliders;
            }

            return Enumerable.Empty<BoxCollider>();
        }

        public IEnumerable<PlacementBoard> GetPlacementBoards()
        {
            if (Board != null)
            {
                yield return Board;
            }
        }

        public void OnBoardStructureDeregistered(PlacementBoard board, IPlacementBoardStructure structure)
        {
        }

        public void OnBoardStructureRegistered(PlacementBoard board, IPlacementBoardStructure structure)
        {
            Hardwired.LogDebug($"JunctionBox.OnBoardStructureRegistered: '{structure?.GetType().Name}'");
        }

        public void OnMemberAdded(ElectricalBox member)
        {
        }

        public void OnMemberRemoved(ElectricalBox member)
        {
        }

        public void OnMembersChanged()
        {
        }

        public IEnumerable<ElectricalComponent> GetHostedComponents()
        {
            return Board?.Structures.SelectMany(structure => structure.Transform.GetComponents<ElectricalComponent>())
                ?? Enumerable.Empty<ElectricalComponent>();
        }

        //public virtual IEnumerable<ElectricalComponent> GetHostedComponents()

        public static void DrawImGui()
        {
            foreach (var junctionBoxRef in _allJunctionBoxes)
            {
                if (junctionBoxRef.TryGetTarget(out var junctionBox))
                {
                    junctionBox.DrawImGuiInternal();
                }
            }
        }


        private void DrawImGuiInternal()
        {
            if (!IsOpen || IsOccluded) { return; }

            if (_creatingWireStartTeriminal != null)
            {
                ImGuiExtensions.Rendering.LineThickness = 2;
                
                ImGuiExtensions.Rendering.RenderingColor = ImGuiColor.Integer.Green;
                ImGuiExtensions.Rendering.DrawWireSphere(_creatingWireStartTeriminal.Collider.transform.position, 0.05f);
            }

            // Render each connection wire
            Vector3 wireOffset = Vector3.zero;
            foreach (var connection in _connections)
            {
                ImGuiExtensions.Rendering.LineThickness = 4;

                if (connection.from.Parent is ElectricalBoxTerminalBlock)
                {
                    var fromConductorType = ElectricalBoxTerminalBlock.GetConductorType(connection.from);
                    ImGuiExtensions.Rendering.RenderingColor = CableSpan.GetLineDebugRenderColor(fromConductorType);
                }
                else
                {
                    ImGuiExtensions.Rendering.RenderingColor = ImGuiColor.Integer.Orange;
                }

                // Get start & end points
                Vector3 startPoint = GetTerminalConnectionPosition(connection.from) + wireOffset;
                Vector3 endPoint = GetTerminalConnectionPosition(connection.to) + wireOffset;
            
                ImGuiExtensions.Rendering.DrawLineSimple(startPoint, endPoint);

                // Offset each wire up by a small amount, to avoid clipping
                wireOffset += 0.005f * Vector3.up;
            }
        }

        /// <summary>
        /// Gets the world position that wires should render to/from for the given "terminal", for rendering wires inside the junction box.
        /// </summary>
        /// <returns></returns>
        private Vector3 GetTerminalConnectionPosition(Interactable terminal)
        {
            if (terminal.Parent is ElectricalBoxTerminalBlock terminalBlock)
            {
                var connection = GetConnectionForTerminal(terminal);
                var wireType = ElectricalBoxTerminalBlock.GetConductorType(terminal);
                return terminalBlock?.GetTerminalConnectionPosition(connection, wireType) ?? Vector3.zero;
            }
            
            return terminal.Collider.bounds.center;
        }

        private Connection GetConnectionForTerminal(Interactable terminal)
        {
            double DistanceTo(Connection c)
            {
                return (terminal.Collider.transform.position - c.Transform.position).magnitude;
            }

            return OpenEnds.OrderBy(DistanceTo).First();
        }

        private void AddConnection(Interactable fromTerminal, Interactable toTerminal)
        {
            if (fromTerminal.Parent is ElectricalBoxTerminalBlock && toTerminal.Parent is ElectricalBoxTerminalBlock)
            {
                HardwiredCableComponent.CustomConnections.Add(new HardwiredCable.CustomJunctionConnection
                {
                    From = GetConnectionForTerminal(fromTerminal),
                    FromConductor = ElectricalBoxTerminalBlock.GetConductorType(fromTerminal),
                    To = GetConnectionForTerminal(toTerminal),
                    ToConductor = ElectricalBoxTerminalBlock.GetConductorType(toTerminal),
                });
            }
            else if (fromTerminal.Parent is ElectricalBoxTransformerCoil || toTerminal.Parent is ElectricalBoxTransformerCoil)
            {
                // If connecion was made in reverse ("from" transformer to terminal block, swap the from and to terminals)
                if (fromTerminal.Parent is ElectricalBoxTransformerCoil)
                {
                    var tmp = toTerminal;
                    toTerminal = fromTerminal;
                    fromTerminal = tmp;
                }

                // Cast the "to" terminal's parent into a transformer coil (should always work because of if check and swap above)
                var transformerCoil = toTerminal.Parent as ElectricalBoxTransformerCoil;
                System.Diagnostics.Debug.Assert(transformerCoil != null);

                var fromConnection = GetConnectionForTerminal(fromTerminal);
                var fromCableSpan = fromConnection?.GetCableSpan();

                if (fromConnection == null || fromCableSpan == null)
                {
                    return;
                }

                var fromEndpoint = new CableSpan.Endpoint(HardwiredCableComponent, fromConnection);
                var fromConductor = ElectricalBoxTerminalBlock.GetConductorType(fromTerminal);
                var fromNode = fromCableSpan.GetNode(fromEndpoint, fromConductor);

                ElectricalBoxTransformer transformer = transformerCoil.GetComponent<ElectricalBoxTransformer>();

                Hardwired.LogDebug($"JunctionBox.AddConnection(transformer to node: '{fromNode?.DebugName}')");

                if (toTerminal.Action == InteractableType.Button2)
                {
                    transformer.PrimaryNodeA = fromNode;
                }
                else if (toTerminal.Action == InteractableType.Button3)
                {
                    transformer.PrimaryNodeB = fromNode;
                }
                else if (toTerminal.Action == InteractableType.Button4)
                {
                    transformer.PrimaryNodeC = fromNode;
                }
                else if (toTerminal.Action == InteractableType.Button6)
                {
                    transformer.SecondaryNodeA = fromNode;
                }
                else if (toTerminal.Action == InteractableType.Button7)
                {
                    transformer.SecondaryNodeB = fromNode;
                }
                else if (toTerminal.Action == InteractableType.Button8)
                {
                    transformer.SecondaryNodeC = fromNode;
                }
            }

            // Add to list of connections to render
            _connections.Add((fromTerminal, toTerminal));
        }

        private List<(Interactable from, Interactable to)> _connections = new();

        /// <summary>
        /// Called from JunctionBoxTerminalBlock to handle interactions with a terminal in the junction box.
        /// Allows creating new custom connections in the junction by clicking on the source terminal followed by the destination terminal.
        /// </summary>
        /// <param name="terminal"></param>
        /// <param name="conductorType"></param>
        /// <param name="doAction"></param>
        /// <returns></returns>
        public DelayedActionInstance InteractWithTerminal(Interactable terminal, bool doAction)
        {
            DelayedActionInstance actionMessage = new()
            {
                ActionMessage = terminal.ContextualName
            };

            if (_creatingWireStartTeriminal == terminal)
            {
                actionMessage.ExtendedMessage = $"Cannot connect back to source";
                return actionMessage.Fail();
            }

            if (!doAction)
            {
                return actionMessage.Succeed();
            }

            if (_creatingWireStartTeriminal == null)
            {
                _creatingWireStartTeriminal = terminal;
            }
            else
            {
                AddConnection(_creatingWireStartTeriminal, terminal);
                _creatingWireStartTeriminal = null;
            }

            return actionMessage.Succeed();
        }

        public override void UpdateStateVisualizer(bool visualOnly = false)
        {
            base.UpdateStateVisualizer(visualOnly);

            foreach (var interactable in Interactables)
            {
                interactable.CacheBounds();
            }
        }

        public void PatchOnLoad()
        {
            this.ReplaceMaterialWithColor(PaintableMaterial, ColorType.Gray);
            this.SetExitTool(PrefabNames.Drill);
        }
    }
}