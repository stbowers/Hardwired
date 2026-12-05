#nullable enable

using System.Collections.Generic;
using System.Xml.Serialization;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Hardwired.Networks;
using Hardwired.Objects.Electrical;
using LibConstruct;

namespace Hardwired.Prefabs.JunctionBox
{
    [XmlInclude(typeof(ElectricalBoxSaveData))]
    public class ElectricalBoxSaveData : CableSaveSaveData
    {
        [XmlElement]
        public PlacementBoardHostSaveData? Board;

        [XmlElement]
        public List<ElectricalBoxConnectionSaveData> Connections = new();
    }

    [XmlInclude(typeof(ElectricalBoxConnectionSaveData))]
    public class ElectricalBoxConnectionSaveData
    {
        [XmlElement]
        public long FromReferenceId;

        [XmlElement]
        public InteractableType FromInteraction;

        [XmlElement]
        public long ToReferenceId;

        [XmlElement]
        public InteractableType ToInteraction;
    }

    [XmlInclude(typeof(ElectricalBoxTerminalBlockSaveData))]
    public class ElectricalBoxTerminalBlockSaveData : StructureSaveData
    {
        [XmlElement]
        public PlacementBoardStructureSaveData? Board;
    }
}