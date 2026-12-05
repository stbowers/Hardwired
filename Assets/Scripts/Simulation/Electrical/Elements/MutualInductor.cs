#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Hardwired.Utility;
using MathNet.Numerics;
using UnityEngine.Assertions;

namespace Hardwired.Simulation.Electrical.Elements
{
    /// <summary>
    /// Represents a single inductor capable of being "coupled" to other inductors, causing mutual inductance.
    /// 
    /// NOTE - this is a distinct element from just a normal inductor, as a normal inductor would only add a complex impedance to the circuit.
    /// While the math behind a "normal" inductor and mutual inductor are similar, mechanically they have to be treated differently by the solver.
    /// </summary>
    public class MutualInductor : DipoleCircuitElementBase, ICircuitElement
    {
        /// <summary>
        /// Unknown representing the current through this inductor.
        /// 
        /// NOTE - strictly speaking, this unknown isn't *required*, because our solver works in the frequency domain, so we can write the current through an inductor
        /// as a normal node current, i.e. `I = V/sL`.
        /// However, by using a separate unknown we can instead write the inductor as a node voltage, `V = I * sL`, which makes it *much easier* to model mutual inductance,
        /// because the self inductance terms can be added separately from the mutual inductance terms, and each pair of mutual inductors can add their own mutual inductance
        /// independent of other inductors.
        /// The alternative approach would require knowing all mutual inductors ahead of time and computing an inverse admittance matrix with them all combined.
        /// </summary>
        private MNASolver.Unknown _i;

        private List<MutualInductance> _mutualInductances = new();

        private double? _appliedWL;

        public double Inductance { get; set; }

        public override Complex Current => Circuit.Solver.GetValueOrDefault(_i);

        public MutualInductor(Circuit circuit, MNASolver.Unknown nodeA, MNASolver.Unknown nodeB) : base(circuit, nodeA, nodeB)
        {
            circuit.Solver.AddResistance(NodeA, MNASolver.Unknown.GROUND, Resistor.R_OPEN);
            circuit.Solver.AddResistance(NodeB, MNASolver.Unknown.GROUND, Resistor.R_OPEN);

            _i = circuit.Solver.AddUnknownInductorCurrent(NodeA, NodeB);
        }

        public override void Dispose()
        {
            RemoveState();

            Circuit.Solver.AddResistance(NodeA, MNASolver.Unknown.GROUND, -Resistor.R_OPEN);
            Circuit.Solver.AddResistance(NodeB, MNASolver.Unknown.GROUND, -Resistor.R_OPEN);

            foreach (var m in _mutualInductances.ToList())
            {
                m.Dispose();
            }

            _i.RemoveReference();
            _i = null!;

            base.Dispose();
        }

        /// <summary>
        /// Couples this inductor to the given other inductor with the given coupling factor, k (where the mutal inductance, M, is given by `M = k * sqrt(L1 * L2))
        /// </summary>
        /// <param name="other"></param>
        /// <param name="couplingFactor"></param>
        public void CoupleTo(MutualInductor other, double couplingFactor)
        {
            Assert.AreEqual(Circuit, other.Circuit);

            var m = new MutualInductance(this, other, couplingFactor);
            _mutualInductances.Add(m);
            other._mutualInductances.Add(m);
        }

        public override void UpdateState()
        {
            base.UpdateState();

            // Update all mutual inductances
            foreach (var m in _mutualInductances)
            {
                // Only update mutual inductances for which this is the "primary" inductor, so we don't double-update
                m.UpdateState();
            }

            var w = 2f * Math.PI * Circuit.Frequency;
            var wL = w * Inductance;

            // If wL hasn't changed, nothing to update...
            if (_appliedWL.HasValue && Math.Abs(_appliedWL.Value - wL) < 0.1) { return; }

            // Remove old state
            RemoveState();

            Circuit.Solver.AddSelfInductance(_i, wL);
            _appliedWL = wL;
        }

        public override void ApplyState()
        {
            base.ApplyState();
        }

        private void RemoveState()
        {
            if (_appliedWL != null)
            {
                Circuit.Solver.AddSelfInductance(_i, -_appliedWL.Value);
                _appliedWL = null;
            }
        }

        private class MutualInductance : IDisposable
        {
            public MutualInductor InductorA { get; }
            public MutualInductor InductorB { get; }
            private double CouplingCoefficient { get; }

            private double? _appliedWM;

            public MutualInductance(MutualInductor a, MutualInductor b, double k)
            {
                InductorA = a;
                InductorB = b;
                CouplingCoefficient = k;
            }

            public void Dispose()
            {
                RemoveState();

                InductorA._mutualInductances.Remove(this);
                InductorB._mutualInductances.Remove(this);
            }

            public void UpdateState()
            {
                var w = 2f * Math.PI * InductorA.Circuit.Frequency;
                var m = CouplingCoefficient * Math.Sqrt(InductorA.Inductance * InductorB.Inductance);
                var wM = w * m;

                if (_appliedWM.HasValue && Math.Abs(_appliedWM.Value - wM) < 0.1) { return; }

                RemoveState();

                InductorA.Circuit.Solver.AddMutualInductance(InductorA._i, InductorB._i, wM);
                _appliedWM = wM;
            }

            private void RemoveState()
            {
                if (_appliedWM != null)
                {
                    InductorA.Circuit.Solver.AddMutualInductance(InductorA._i, InductorB._i, -_appliedWM.Value);

                    _appliedWM = null;
                }
            }
        }
    }
}
