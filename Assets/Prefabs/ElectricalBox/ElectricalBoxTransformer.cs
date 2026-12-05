#nullable enable

using System.Collections.Generic;
using System.Numerics;
using System.Text;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Util;
using Hardwired.Objects.Electrical;
using Hardwired.Simulation.Electrical;
using Hardwired.Simulation.Electrical.Elements;
using Hardwired.Utility;
using Hardwired.Utility.Extensions;
using UnityEngine;

namespace Hardwired.Prefabs.JunctionBox
{
    public class ElectricalBoxTransformer : ElectricalComponent
    {
        private MutualInductor? _primaryCoilA;
        private MutualInductor? _primaryCoilB;
        private MutualInductor? _secondaryCoilA;
        private MutualInductor? _secondaryCoilB;

        public MNASolver.Unknown? PrimaryNodeA { get; set; }
        public MNASolver.Unknown? PrimaryNodeB { get; set; }
        public MNASolver.Unknown? PrimaryNodeC { get; set; }
        public MNASolver.Unknown? SecondaryNodeA { get; set; }
        public MNASolver.Unknown? SecondaryNodeB { get; set; }
        public MNASolver.Unknown? SecondaryNodeC { get; set; }

        public double Ratio { get; set; } = 1.0;

        public Complex PrimaryVoltage { get; private set; }

        public Complex SecondaryVoltage { get; private set; }

        public Complex PrimaryCurrent { get; private set; }

        public Complex SecondaryCurrent { get; private set; }

        public double PrimaryApparentPower { get; private set; }

        public double SecondaryApparentPower { get; private set; }

        public override void BuildPassiveToolTip(StringBuilder stringBuilder)
        {
            base.BuildPassiveToolTip(stringBuilder);

            bool altKey = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);

            if (altKey)
            {
                stringBuilder.AppendLine($"Transforms AC power from one voltage level to another.");
                stringBuilder.AppendLine($"Modeled as two coupled inductors with a fixed winding ratio of 1:N.");
                stringBuilder.AppendLine($"The output voltage is N times the input voltage.");
                stringBuilder.AppendLine($"The output current is 1/N times the input current.");
                stringBuilder.AppendLine($"Power is conserved (ignoring losses), so increasing voltage reduces current proportionally.");
                stringBuilder.AppendLine($"Higher voltages are ideal for long transmission lines, since lower current reduces resistive losses in cables.");

                stringBuilder.AppendLine($"\n");
            }
            else
            {
                stringBuilder.AppendLine($"Press [alt] for description");
            }

            stringBuilder.AppendLine($"N: {Ratio}");
            stringBuilder.AppendLine($"L1: {_primaryCoilA?.Inductance}:{_primaryCoilB?.Inductance}");
            stringBuilder.AppendLine($"L2: {_secondaryCoilA?.Inductance}:{_secondaryCoilB?.Inductance}");
            stringBuilder.AppendLine($"ΔV(In): {PrimaryVoltage.ToStringPrefix(InputCircuit?.Frequency, "V", "yellow")} | ΔV(Out): {SecondaryVoltage.ToStringPrefix(InputCircuit?.Frequency, "V", "yellow")}");
            stringBuilder.AppendLine($"I(In): {PrimaryCurrent.ToStringPrefix(InputCircuit?.Frequency, "A", "yellow")} | I(Out): {SecondaryCurrent.ToStringPrefix(InputCircuit?.Frequency, "A", "yellow")}");
            stringBuilder.AppendLine($"P(In): {PrimaryApparentPower.ToStringPrefix("VA", "yellow")} | P(Out): {SecondaryApparentPower.ToStringPrefix("VA", "yellow")}");
        }

        private void EnsureInitialized(Circuit circuit)
        {
            EnsureCoilInitialized(circuit, ref _primaryCoilA, ref _primaryCoilB, PrimaryNodeA, PrimaryNodeB, PrimaryNodeC);
            EnsureCoilInitialized(circuit, ref _secondaryCoilA, ref _secondaryCoilB, SecondaryNodeA, SecondaryNodeB, SecondaryNodeC);
        }

        private void EnsureCoilInitialized(Circuit circuit, ref MutualInductor? coilA, ref MutualInductor? coilB, MNASolver.Unknown? nodeA, MNASolver.Unknown? nodeB, MNASolver.Unknown? nodeC)
        {
            // If center tap (node "B") is connected, ensure coil "A" is connected from A to B, and coil "B" is connected from B to C
            if (nodeB != null)
            {
                EnsureCoilInitialized(circuit, ref coilA, nodeA, nodeB);
                EnsureCoilInitialized(circuit, ref coilB, nodeB, nodeC);
            }
            // Otherwise, coil "A" should be connected directly from A to C, and coil "B" should not be connected at all
            else
            {
                EnsureCoilInitialized(circuit, ref coilA, nodeA, nodeC);
                EnsureCoilInitialized(circuit, ref coilB, null, null);
            }
        }

        private void EnsureCoilInitialized(Circuit circuit, ref MutualInductor? coil, MNASolver.Unknown? nodeA, MNASolver.Unknown? nodeC)
        {
            // Check if the existing coil is still valid
            if (coil != null && coil.Circuit == circuit && coil.NodeA == nodeA && coil.NodeB == nodeC)
            {
                return;
            }

            // Remove old coil (no longer valid)
            coil?.Dispose();
            coil = null;

            // Check if both ends of the coil are connected, otherwise don't create the coil
            if (nodeA == null || nodeC == null)
            {
                return;
            }

            // Create new coil
            coil = new(circuit, nodeA, nodeC);

            // Couple to other coils
            if (_primaryCoilA != null && _primaryCoilA != coil)
            {
                coil.CoupleTo(_primaryCoilA, 0.98);
            }
            if (_primaryCoilB != null && _primaryCoilB != coil)
            {
                coil.CoupleTo(_primaryCoilB, 0.98);
            }
            if (_secondaryCoilA != null && _secondaryCoilA != coil)
            {
                coil.CoupleTo(_secondaryCoilA, 0.98);
            }
            if (_secondaryCoilB != null && _secondaryCoilB != coil)
            {
                coil.CoupleTo(_secondaryCoilB, 0.98);
            }
        }

        public override void UpdateState(Circuit circuit)
        {
            base.UpdateState(circuit);

            EnsureInitialized(circuit);

            Hardwired.LogDebug($"JunctionBoxTransformer.UpdateState() -- P_A: {PrimaryNodeA?.DebugName}, P_B: {PrimaryNodeB?.DebugName}, S_A: {SecondaryNodeA?.DebugName}, S_B: {SecondaryNodeB?.DebugName}");

            // Since L = k * N^2, and `Ratio` is the windings ratio between the coils, the inductance ratio will be `Ratio * Ratio`
            double primaryInductance = 10;
            double secondaryInductance = Ratio * Ratio * primaryInductance;

            UpdateCoilInductance(_primaryCoilA, _primaryCoilB, PrimaryNodeB, primaryInductance);
            UpdateCoilInductance(_secondaryCoilA, _secondaryCoilB, SecondaryNodeB, secondaryInductance);

            _secondaryCoilA?.UpdateState();
            _secondaryCoilB?.UpdateState();
            _primaryCoilA?.UpdateState();
            _primaryCoilB?.UpdateState();
        }

        private void UpdateCoilInductance(MutualInductor? coilA, MutualInductor? coilB, MNASolver.Unknown? nodeB, double inductance)
        {
            // If coil "a" is connected to node B (center), it should get 1/4 of the inductance (since it has half the windings, and L = k * N^2)
            if (coilA != null && coilA.NodeB == nodeB)
            {
                coilA.Inductance = inductance / 4.0;
            }
            // Otherwise, coil "a" represents the full coil (from node A to C), so it gets the full inductance
            else if (coilA != null)
            {
                coilA.Inductance = inductance;
            }

            // If coil "b" is present, it always represents only half the coil (never the full coil)
            if (coilB != null)
            {
                coilB.Inductance = inductance / 4.0;
            }
        }

        public override void ApplyState(Circuit circuit)
        {
            base.ApplyState(circuit);

            _primaryCoilA?.ApplyState();
            _primaryCoilB?.ApplyState();
            _secondaryCoilA?.ApplyState();
            _secondaryCoilB?.ApplyState();

            PrimaryVoltage = _primaryCoilA?.VoltageDelta ?? 0f;
            SecondaryVoltage = _secondaryCoilA?.VoltageDelta ?? 0f;
            PrimaryCurrent = _primaryCoilA?.Current ?? 0f;
            SecondaryCurrent = _secondaryCoilA?.Current ?? 0f;
            PrimaryApparentPower = _primaryCoilA?.Power.Magnitude ?? 0f;
            SecondaryApparentPower = _secondaryCoilA?.Power.Magnitude ?? 0f;

            Device?.SetPowerFromThread(InputCableNetwork, Device?.OnOff == true);
        }

        public override void RemoveFrom(Circuit circuit)
        {
            base.RemoveFrom(circuit);

            if (circuit == _primaryCoilA?.Circuit)
            {
                _primaryCoilA?.Dispose();
                _primaryCoilA = null;
                _primaryCoilB?.Dispose();
                _primaryCoilB = null;

                _secondaryCoilA?.Dispose();
                _secondaryCoilA = null;
                _secondaryCoilB?.Dispose();
                _secondaryCoilB = null;
            }
        }
    }
}
