using UnityEngine;
using DSH.Simulation;

namespace DSH.Presentation
{
    public sealed class FrameDataAsset : ScriptableObject
    {
        [SerializeField, HideInInspector] private MoveRow[] rows;
        public MoveSet CreateMoveSet() => new MoveSet(rows);
#if UNITY_EDITOR
        public void SetImportedRows(MoveRow[] imported) => rows = imported;
#endif
    }
}
