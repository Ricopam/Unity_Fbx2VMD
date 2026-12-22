using UnityEngine;

namespace FbxMotion.FBXImporter
{
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(CorrectionPassOrder.LateVisualGrounding)]
    public class PoseSpaceLateVisualGroundingCorrection : MonoBehaviour
    {
        [SerializeField] private PoseSpaceRetargeter retargeter;

        public void Initialize(PoseSpaceRetargeter owner)
        {
            retargeter = owner;
            enabled = retargeter != null;
        }

        private void Awake()
        {
            if (retargeter == null)
            {
                retargeter = GetComponent<PoseSpaceRetargeter>();
            }
        }

        private void LateUpdate()
        {
            if (retargeter == null)
            {
                return;
            }

            retargeter.ApplyLateVisualGroundingCorrection();
        }
    }
}
