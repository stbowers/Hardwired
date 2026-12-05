#nullable enable

using Assets.Scripts.Objects;
using Assets.Scripts.UI.ImGuiUi;
using Hardwired.Simulation.Electrical;
using UnityEngine;

namespace Hardwired.Prefabs.JunctionBox
{
    public interface IElectricalBoxStructure
    {
        public Vector3 GetTerminalOffset(Interactable terminal);
        public ImGuiColor? GetTerminalWireColor(Interactable terminal);

        public MNASolver.Unknown? GetTerminalNode(Interactable terminal);
        public void SetTerminalNode(Interactable terminal, MNASolver.Unknown node);
    }
}