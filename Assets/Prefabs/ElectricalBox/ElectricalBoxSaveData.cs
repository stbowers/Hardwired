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
        public List<ElectricalBoxConnectionSaveData> JunctionConnections = new();
    }

    [XmlInclude(typeof(ElectricalBoxConnectionSaveData))]
    public class ElectricalBoxConnectionSaveData
    {
        [XmlElement]
        public int FromConnection;

        [XmlElement]
        public CableSpan.ConductorType FromConductorType;

        [XmlElement]
        public int ToConnection;

        [XmlElement]
        public CableSpan.ConductorType ToConductorType;
    }

    [XmlInclude(typeof(ElectricalBoxTerminalBlockSaveData))]
    public class ElectricalBoxTerminalBlockSaveData : StructureSaveData
    {
        [XmlElement]
        public PlacementBoardStructureSaveData? Board;
    }
}