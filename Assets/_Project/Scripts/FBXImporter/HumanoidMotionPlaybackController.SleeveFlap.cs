using System;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace Fbx2Vmd.FBXImporter
{
    internal sealed partial class HumanoidMotionPlaybackController
    {
        private HumanoidSleeveFlapField _sleeveFlapField;
        private HumanoidHandPushoutTrack[] _sleeveFlapTracks;

        /// <summary>소매 날개 밀어내기 사용 여부. 끄면 다음 준비부터 기록·적용하지 않음.</summary>
        internal bool UseSleeveFlapPushout { get; set; } = true;

        // 손 밀어내기와 같이 프레임 편집 없는 자세 기준으로 기록함.
        private bool CanUseSleeveFlapPushout => !_isPreparingHandPushout && _sleeveFlapTracks != null &&
            (_poseCorrectionDocument == null || _poseCorrectionDocument.FrameCount == 0);

        // 건너뛴 프레임을 보간한 뒤 날개별 끝 이동 궤적을 손 밀어내기와 같은 방식(앞뒤 팽창·가우시안·프레임당 8mm)으로 평활함.
        private void FinishSleeveFlapPushout(HumanoidSleeveFlapField field, Vector3[][] raw)
        {
            var tracks = new HumanoidHandPushoutTrack[raw.Length];
            bool hasTrack = false;
            for (int i = 0; i < raw.Length; i++)
            {
                HumanoidSleeveFlapField.FillSkippedFrames(raw[i]);
                hasTrack |= (tracks[i] = HumanoidHandPushoutTrack.Build(raw[i])) != null;
            }
            _sleeveFlapField = field;
            _sleeveFlapTracks = hasTrack ? tracks : null;
        }

        // 날개는 재생이 쓰지 않는 본이라 쓰지 않는 프레임에도 쉬는 회전으로 되돌려 이전 프레임 회전이 남지 않게 함.
        private void ApplySleeveFlapPushout(float frame)
        {
            if (_sleeveFlapField == null)
                return;
            if (!CanUseSleeveFlapPushout)
            {
                _sleeveFlapField.ResetToRest();
                return;
            }
            for (int i = 0; i < _sleeveFlapTracks.Length; i++)
                _sleeveFlapField.Apply(i, _sleeveFlapTracks[i]?.Sample(frame) ?? Vector3.zero);
        }

        // 날개 궤적이 바뀌면 같은 클립이라도 재생 모습이 달라지므로 자세 캐시 키에 포함함.
        private string GetSleeveFlapCacheIdentity()
        {
            if (!CanUseSleeveFlapPushout)
                return string.Empty;
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            foreach (HumanoidHandPushoutTrack track in _sleeveFlapTracks)
            {
                writer.Write(track != null);
                track?.WriteCacheIdentity(writer);
            }
            writer.Flush();
            stream.Position = 0;
            using var hash = SHA256.Create();
            return "\nsleeve-flap:" + BitConverter.ToString(hash.ComputeHash(stream));
        }

        private void ClearSleeveFlapPushout()
        {
            _sleeveFlapField?.ResetToRest();
            _sleeveFlapField = null;
            _sleeveFlapTracks = null;
        }
    }
}
