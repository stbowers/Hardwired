#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.UI.ImGuiUi;
using Assets.Scripts.Util;
using Hardwired.Objects;
using Hardwired.Objects.Electrical;
using Hardwired.Simulation.Electrical;
using Hardwired.Simulation.Electrical.Elements;
using Hardwired.Utility;
using Hardwired.Utility.Extensions;
using Networks;
using UI.ImGuiUi;
using UI.ImGuiUi.Debug;
using UnityEngine;
using UnityEngine.Assertions.Must;

using Vector3 = UnityEngine.Vector3;

namespace Hardwired.Networks
{
    /// <summary>
    /// Represents a contiguous span of cables in a cable network.
    /// A straight run of cables without any breaks, junctions, etc, can be treated as a single cable for calculations.
    /// </summary>
    public class CableSpan
    {
        /// <summary>
        /// Identifies a wire type in a connection, which can be used to get different nodes for different "wires" in a cable
        /// </summary>
        public enum ConductorType
        {
            /// <summary>
            /// The positive (DC) or "live" (AC) wire.
            /// </summary>
            Line1,

            /// <summary>
            /// The "live" wire for phase 2 for multi-phase AC cables (not used for DC or single phase AC)
            /// </summary>
            Line2,

            /// <summary>
            /// The "live" wire for phase 3 for multi-phase AC cables (not used for DC or single phase AC)
            /// </summary>
            Line3,

            /// <summary>
            /// The negative/common (DC) or neutral (AC) wire.
            /// 
            /// This is usually not used explicitly, because the common pin does not need to be referenced in most cases
            /// </summary>
            Neutral,
        }

        /// <summary>
        /// Represents a "conductor" or individual wire within a cable span.
        /// Each conductor is modeled as a resistor between two nodes.
        /// </summary>
        public class Conductor : IDisposable
        {
            public MNASolver.Unknown? NodeA { get; set; }

            public MNASolver.Unknown? NodeB { get; set; }

            public Resistor? Resistor { get; set; }

            public void Dispose()
            {
                NodeA?.RemoveReference();
                NodeB?.RemoveReference();
                Resistor?.Dispose();
            }
        }

        /// <summary>
        /// Represents an endpoint of a cable span.
        /// Can either be a single connection, representing a endpoint of a straight section of cable,
        /// or a HardwiredCable and Connection pair, representing that endpoint connecting to a junction.
        /// 
        /// Keeping a reference to the actual junction cable in the case of a junction endpoint
        /// allows us to differentiate from the "open" end of a junction and the actual "internal" end
        /// of the junction in the case of a span containing only a junction.
        /// 
        /// Keeping a reference to the connection for junction endpoints is also required, in order to
        /// differentiate the ends of a cable span that looped back on itself, connecting to a junction in
        /// two or more places.
        /// </summary>
        public class Endpoint
        {
            public Connection? Connection { get; }

            public HardwiredCable? Junction { get; }

            public Endpoint(Connection connection)
            {
                Connection = connection;
            }

            public Endpoint(HardwiredCable junction, Connection connection)
            {
                Connection = connection;
                Junction = junction;
            }

            public override string ToString()
                => Connection != null ? $"Connection({Connection.GetHashCode()})" : $"Junction({Junction?.GetHashCode()})";

            public override bool Equals(object? obj)
                => obj is Endpoint other
                && Connection == other.Connection
                && Junction == other.Junction;

            public override int GetHashCode()
                => HashCode.Combine(Connection?.GetHashCode(), Junction?.GetHashCode());

            [return: NotNullIfNotNull("connection")]
            public static implicit operator Endpoint?(Connection? connection) => connection != null ? new(connection) : null;

            public static bool operator ==(Endpoint? a, Endpoint? b)
                => a?.Equals(b) ?? ReferenceEquals(b, null);

            public static bool operator !=(Endpoint? a, Endpoint? b)
                => !a?.Equals(b) ?? !ReferenceEquals(b, null);
        }


        private List<HardwiredCable> _cables = new();
        private static int _nextId;

        public int Id { get; private set; } = Interlocked.Add(ref _nextId, 1);

        public IReadOnlyList<HardwiredCable> Cables => _cables.AsReadOnly();

        public Conductor? Line1 { get; private set; }

        public Conductor? Line2 { get; private set; }

        public Conductor? Line3 { get; private set; }

        public Conductor? NeutralLine { get; private set; }

        /// <summary>
        /// Gets the resistance, in ohms, of a single conductor in this cable span (assumes all conductors are the same)
        /// </summary>
        public double Resistance { get; private set; }

        /// <summary>
        /// Gets the connection that represents "side A" of this span, or null if not yet initialized.
        /// 
        /// This connection may either be the termination of a straight section of cable, potentially attaching to a device, or
        /// the endpoint of a cable junction attached to the end of this span.
        /// </summary>
        public Endpoint? EndpointA { get; private set; }

        /// <summary>
        /// Gets the connection that represents "side B" of this span, or null if not yet initialized.
        /// 
        /// This connection may either be the termination of a straight section of cable, potentially attaching to a device, or
        /// the endpoint of a cable junction attached to the end of this span.
        /// </summary>
        public Endpoint? EndpointB { get; private set; }

        public Circuit Circuit { get; private set; }

        public MNASolver.Unknown? CommonNode { get; private set; } = MNASolver.Unknown.GROUND;

        public CableSpan(Circuit circuit)
        {
            Circuit = circuit;
        }

        public void UpdateState()
        {
            // Calculate the resistance to give each line, based on how many lines are being simulated with a resistor (not including `CommonNode` if there is no `NeutralLine`).
            // based on teh assumption that the total resistance of the entire span if all lines were in parallel should be `Resistance`
            // :. R_total = Resistance = 1 / N * (1 / R_line) = R_line / N
            // :. N*R_total = R_line
            var nSimulatedLines
                = (Line1 != null ? 1 : 0)
                + (Line2 != null ? 1 : 0)
                + (Line3 != null ? 1 : 0)
                + (NeutralLine != null ? 1 : 0);
            var perLineResistance = nSimulatedLines * Resistance;

            if (Line1 != null)
            {
                UpdateConductor(Line1, perLineResistance);
            }

            if (Line2 != null)
            {
                UpdateConductor(Line2, perLineResistance);
            }

            if (Line3 != null)
            {
                UpdateConductor(Line3, perLineResistance);
            }

            // If using 3-phase power, we must have a fully simulated neutral line to allow for unbalanced return currents...
            if (Line1 != null && Line2 != null)
            {
                CommonNode?.RemoveReference();
                CommonNode = null;
                NeutralLine ??= new();
            }

            if (NeutralLine != null)
            {
                UpdateConductor(NeutralLine, perLineResistance);
            }
        }

        private void UpdateConductor(Conductor conductor, double resistance)
        {
            // Ensure both nodes are allocated
            conductor.NodeA ??= Circuit.Solver.AddUnknown("CableSpanNodeVoltage");
            conductor.NodeB ??= Circuit.Solver.AddUnknown("CableSpanNodeVoltage");

            // Ensure resistor is allocated
            conductor.Resistor ??= new Resistor(Circuit, conductor.NodeA, conductor.NodeB);

            // Update resistor
            conductor.Resistor.Resistance = resistance;
            conductor.Resistor.UpdateState();
        }

        public void ApplyState()
        {
            Line1?.Resistor?.ApplyState();
            Line2?.Resistor?.ApplyState();
            Line3?.Resistor?.ApplyState();
            NeutralLine?.Resistor?.ApplyState();
        }

        public void Clear()
        {
            _cables.Clear();
            EndpointA = null;
            EndpointB = null;
            Resistance = 0;

            // Clean up conductors
            Line1?.Dispose();
            Line1 = null;

            Line2?.Dispose();
            Line2 = null;

            Line3?.Dispose();
            Line3 = null;

            NeutralLine?.Dispose();
            NeutralLine = null;

            CommonNode?.RemoveReference();
            CommonNode = null;
        }

        public void AddCable(HardwiredCable cable, Endpoint endpointA, Endpoint endpointB)
        {
            // Ignore if this cable is already in this span
            if (_cables.Contains(cable))
            {
                return;
            }

            _cables.Add(cable);

            Resistance += cable.Resistance;

            UpdateEndpoints(endpointA, endpointB);
        }

        public void AddSpan(CableSpan other)
        {
            if (this == other) { return; }

            _cables.AddRange(other.Cables);
            Resistance += other.Resistance;

            foreach (var cable in other.Cables)
            {
                if (cable.IsJunction)
                {
                    foreach (var connection in cable.Cable?.OpenEnds ?? Enumerable.Empty<Connection>())
                    {
                        if (connection.GetCableSpan() == other)
                        {
                            connection.SetCableSpan(this);
                        }
                    }
                }
                else
                {
                    var connectionA = cable.Cable?.OpenEnds[0];
                    var connectionB = cable.Cable?.OpenEnds[1];
                    connectionA?.SetCableSpan(this);
                    connectionB?.SetCableSpan(this);
                }
            }

            // Update the endpoints of this span given the endpoints of the other span
            if (other.EndpointA != null && other.EndpointB != null)
            {
                UpdateEndpoints(other.EndpointA, other.EndpointB);
            }
        }

        /// <summary>
        /// Updates the connections that mark the endpoints of this span (ConnectionA and ConnectionB) assuming another cable (or span) was
        /// just added with the given endpoints `a` and `b`.
        /// If either `a` or `b` matches an existing end for this span, that end will be replaced with the opposite
        /// </summary>
        /// <param name="a"></param>
        /// <param name="b"></param>
        private void UpdateEndpoints(Endpoint a, Endpoint b)
        {
            a.Connection?.SetCableSpan(this);
            b.Connection?.SetCableSpan(this);

            // If endpoints are uninitialized, set them to the endpoints of this section
            if (EndpointA == null || EndpointB == null)
            {
                EndpointA = a;
                EndpointB = b;
                return;
            }

            // Otherwise, determine if either 'a' or 'b' match either existing endpoint of this span,
            // and if so update that endpoint to the opposite of whichever one matched.

            var peerA = a.Connection?.GetPeer();
            var peerB = b.Connection?.GetPeer();

            if (EndpointA == peerA)
            {
                EndpointA = b;
            }
            else if (EndpointA == peerB)
            {
                EndpointA = a;
            }
            else if (EndpointB == peerA)
            {
                EndpointB = b;
            }
            else if (EndpointB == peerB)
            {
                EndpointB = a;
            }
        }

        /// <summary>
        /// Get the solver node for the given connection to this span for the given conductor.
        /// </summary>
        /// <param name="connection"></param>
        /// <param name="conductorType"></param>
        /// <returns></returns>
        /// <exception cref="InvalidOperationException"></exception>
        public MNASolver.Unknown? GetNode(Endpoint endpoint, ConductorType conductorType)
        {
            // If getting the "neutral" line, but no neutral line has actually been set,
            // return the "common node"
            if (conductorType == ConductorType.Neutral && NeutralLine == null)
            {
                return CommonNode;
            }

            var conductor = GetConductor(conductorType);

            var peer = endpoint.Connection?.GetPeer();

            if (endpoint == EndpointA || peer == EndpointA)
            {
                return conductor?.NodeA;
            }
            else if (endpoint == EndpointB || peer == EndpointB)
            {
                return conductor?.NodeB;
            }
            else
            {
                throw new InvalidOperationException($"The provided connection does not attach to this cable span. ({Circuit.Id}, {endpoint})");
            }
        }

        public MNASolver.Unknown GetOrCreateNode(Endpoint endpoint, ConductorType conductorType)
        {
            var node = GetNode(endpoint, conductorType);

            // Always create non-neutral nodes if they're not already created
            if (node == null && conductorType != ConductorType.Neutral)
            {
                node = Circuit.Solver.AddUnknown("CableSpanNodeVoltage");
                SetNode(node, endpoint, conductorType);
            }

            return node ?? MNASolver.Unknown.GROUND;
        }

        /// <summary>
        /// Sets the node used for the given side of the given conductor.
        /// </summary>
        /// <param name="node"></param>
        /// <param name="connection"></param>
        /// <param name="conductorType"></param>
        /// <exception cref="InvalidOperationException"></exception>
        public void SetNode(MNASolver.Unknown node, Endpoint endpoint, ConductorType conductorType)
        {
            // Get current node first
            var currentNode = GetNode(endpoint, conductorType);

            // Ignore if no change
            if (currentNode == node)
            {
                return;
            }

            // Dispose current node before replacing
            currentNode?.RemoveReference();

            // Performance optimization - if setting the "neutral" line, but only one phase
            // is in use, use a single "common node" rather than a pair of nodes connected by resistor.
            // We can then double the resistance in the positive line to account for the current that would flow
            // through the neutral line.
            // We can't do the same generalization for 3-phase power though, since the current flowing through the neutral
            // may be unbalanced with the three phases.
            if (conductorType == ConductorType.Neutral && NeutralLine == null && Line2 == null && Line3 == null)
            {
                CommonNode = node;
                CommonNode.AddReference();
                return;
            }

            var conductor = GetOrCreateConductor(conductorType);

            var peer = endpoint.Connection?.GetPeer();

            if (endpoint == EndpointA || peer == EndpointA)
            {
                conductor.NodeA = node;
                conductor.NodeA.AddReference();
                conductor.Resistor?.Dispose();
                conductor.Resistor = null;
            }
            else if (endpoint == EndpointB || peer == EndpointB)
            {
                conductor.NodeB = node;
                conductor.NodeB.AddReference();
                conductor.Resistor?.Dispose();
                conductor.Resistor = null;
            }
            else
            {
                throw new InvalidOperationException($"The provided connection does not attach to this cable span. ({Circuit.Id}, {endpoint})");
            }

        }

        private Conductor? GetConductor(ConductorType conductorType)
        {
            return conductorType switch
            {
                ConductorType.Line1 => Line1,
                ConductorType.Line2 => Line2,
                ConductorType.Line3 => Line3,
                _ => NeutralLine,
            };
        }

        private Conductor GetOrCreateConductor(ConductorType conductorType)
        {
            return conductorType switch
            {
                ConductorType.Line1 => Line1 ??= new(),
                ConductorType.Line2 => Line2 ??= new(),
                ConductorType.Line3 => Line3 ??= new(),
                _ => NeutralLine ??= new(),
            };
        }

        public string GetPhaseVoltagesDebugText()
        {
            if (EndpointA == null)
            {
                return "Invalid Cable Span";
            }

            StringBuilder stringBuilder = new();

            var l1 = GetNode(EndpointA, ConductorType.Line1);
            var l2 = GetNode(EndpointA, ConductorType.Line2);
            var l3 = GetNode(EndpointA, ConductorType.Line3);
            var n = GetNode(EndpointA, ConductorType.Neutral) ?? MNASolver.Unknown.GROUND;

            Complex? v_l1 = l1 != null ? Circuit.Solver.GetValueOrDefault(l1) : null;
            Complex? v_l2 = l2 != null ? Circuit.Solver.GetValueOrDefault(l2) : null;
            Complex? v_l3 = l3 != null ? Circuit.Solver.GetValueOrDefault(l3) : null;
            var v_n = Circuit.Solver.GetValueOrDefault(n);

            if (v_l1 != null)
            {
                stringBuilder.Append($"V(L1-N): {(v_l1.Value - v_n).Magnitude.ToStringPrefix("V", "yellow")}");

                if (v_l2 != null)
                {
                    stringBuilder.AppendLine($" | V(L1-L2): {(v_l1.Value - v_l2.Value).Magnitude.ToStringPrefix("V", "yellow")}");
                }
                else
                {
                    stringBuilder.AppendLine();
                }
            }

            if (v_l2 != null)
            {
                stringBuilder.Append($"V(L2-N): {(v_l2.Value - v_n).Magnitude.ToStringPrefix("V", "yellow")}");

                if (v_l3 != null)
                {
                    stringBuilder.AppendLine($" | V(L2-L3): {(v_l2.Value - v_l3.Value).Magnitude.ToStringPrefix("V", "yellow")}");
                }
                else
                {
                    stringBuilder.AppendLine();
                }
            }

            if (v_l3 != null)
            {
                stringBuilder.Append($"V(L3-N): {(v_l3.Value - v_n).Magnitude.ToStringPrefix("V", "yellow")}");

                if (v_l1 != null)
                {
                    stringBuilder.AppendLine($" | V(L3-L1): {(v_l3.Value - v_l1.Value).Magnitude.ToStringPrefix("V", "yellow")}");
                }
                else
                {
                    stringBuilder.AppendLine();
                }
            }

            return stringBuilder.ToString();
        }

        public static Vector3 GetLineDebugRenderOffset(ConductorType conductorType)
        {
            return conductorType switch
            {
                ConductorType.Line1 => 0.1f * Vector3.up,
                ConductorType.Line2 => 0.2f * Vector3.up,
                ConductorType.Line3 => 0.3f * Vector3.up,
                _ => Vector3.zero,
            };
        }

        public static uint GetLineDebugRenderColor(ConductorType conductorType)
        {
            return conductorType switch
            {
                ConductorType.Line1 => ImGuiColor.Integer.Red,
                ConductorType.Line2 => ImGuiColor.Integer.Yellow,
                ConductorType.Line3 => ImGuiColor.Integer.Blue,
                _ => ImGuiColor.Integer.Black,
            };
        }

        public void DrawDebugOverlay()
        {
            Vector3? posA = EndpointA?.Connection?.GetConnectionMidpoint();
            Vector3? posB = EndpointB?.Connection?.GetConnectionMidpoint();
            
            if (posA != null && posB != null)
            {
                StringBuilder debugText = new();
                DrawLineDebugOverlay(ConductorType.Line1, debugText);
                DrawLineDebugOverlay(ConductorType.Line2, debugText);
                DrawLineDebugOverlay(ConductorType.Line3, debugText);
                DrawLineDebugOverlay(ConductorType.Neutral, debugText);

                Vector3 centerPoint = (posA.Value + posB.Value) / 2;
                ImGuiExtensions.Rendering.DrawTextInWorld(() =>
                {
                    ImguiHelper.Text($"CableSpan: {Id}");
                    ImguiHelper.Text($"Circuit: {Circuit.Id}");

                    ImguiHelper.Text(debugText.ToString());

                }, centerPoint, GetHashCode());
            }
        }

        private void DrawLineDebugOverlay(ConductorType conductorType, StringBuilder debugText)
        {
            var conductor = GetConductor(conductorType);
            Vector3? posA = EndpointA?.Connection?.GetConnectionMidpoint();
            Vector3? posB = EndpointB?.Connection?.GetConnectionMidpoint();

            if ((conductor != null || conductorType == ConductorType.Neutral) && posA != null && posB != null)
            {
                Vector3 shift = GetLineDebugRenderOffset(conductorType);

                ImGuiExtensions.Rendering.RenderingColor = GetLineDebugRenderColor(conductorType);
                ImGuiExtensions.Rendering.LineThickness = 2f;

                Vector3 screenA = ImGuiExtensions.WorldToScreen(posA.Value + shift);
                Vector3 screenB = ImGuiExtensions.WorldToScreen(posB.Value + shift);
                ImGuiExtensions.Rendering.DrawClippedLine(screenA, screenB);
            }

            if (conductor != null)
            {
                debugText.AppendLine($"{conductorType} Nodes: [{conductor.NodeA?.DebugName}, {conductor.NodeB?.DebugName}]");
                debugText.AppendLine($"{conductorType} Resistance: {conductor.Resistor?.Resistance.ToStringPrefix("Ω")}");
                debugText.AppendLine($"{conductorType} Current: {conductor.Resistor?.Current.ToStringPrefix("A")}");

                var vA = conductor.Resistor?.VoltageA ?? 0;
                var vB = conductor.Resistor?.VoltageB ?? 0;
                var vAvg = (vA + vB) / 2;
                debugText.AppendLine($"{conductorType} Voltage (to ground): {vAvg.ToStringPrefix("V")}");
            }

            if (conductorType == ConductorType.Neutral && CommonNode != null)
            {
                var vComm = Circuit.Solver.GetValueOrDefault(CommonNode);
                debugText.AppendLine($"CommonNode: {CommonNode.DebugName}");
                debugText.AppendLine($"CommonNode Voltage (to ground): {vComm.ToStringPrefix("V")}");
            }
        }
    }
}