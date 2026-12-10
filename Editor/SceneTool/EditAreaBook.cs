using System.Collections.Generic;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// 編集ごとの広さの控え。測った値は、測り残しが無くなったときにまとめて公開する。
    /// 1 つ測るたびに公開しないのは、測っている間じゅう色見本の並びが動いて、押そうとした色見本が逃げるため。
    /// 範囲が変わった編集は、測り直すまで前の値を出し続ける（いったん「分からない」に戻すと、その色が後ろへ飛んでから戻ってくる）
    /// </summary>
    internal sealed class EditAreaBook
    {
        private readonly List<(string editId, int shapeKey)> _wanted = new List<(string, int)>();
        private readonly Dictionary<string, (int shapeKey, float area)> _measured = new Dictionary<string, (int, float)>();
        private readonly Dictionary<string, float> _published = new Dictionary<string, float>();

        /// <summary>
        /// 今ある編集と、その範囲の鍵を伝える。無くなった編集の値は捨てる。公開している値が変わったら true
        /// </summary>
        internal bool Sync(IReadOnlyList<(string editId, int shapeKey)> current)
        {
            _wanted.Clear();
            var ids = new HashSet<string>();
            if (current != null)
            {
                foreach (var entry in current)
                {
                    if (entry.editId == null || !ids.Add(entry.editId)) continue;
                    _wanted.Add(entry);
                }
            }
            bool changed = RemoveMissing(_published, ids);
            RemoveMissing(_measured, ids);
            return PublishIfDone() || changed;
        }

        /// <summary>次に測る編集の id（Sync に渡した並びの順）。測り残しが無ければ null</summary>
        internal string NextPending()
        {
            foreach (var (editId, shapeKey) in _wanted)
            {
                if (!_measured.TryGetValue(editId, out var measured) || measured.shapeKey != shapeKey) return editId;
            }
            return null;
        }

        /// <summary>
        /// 測った広さを入れる。shapeKey は測ったときの範囲の鍵で、Sync に渡した鍵と違えば（測っている間に範囲が変わった）使わない。
        /// 測り残しが無くなったら公開する。公開している値が変わったら true
        /// </summary>
        internal bool Store(string editId, int shapeKey, float area)
        {
            foreach (var wanted in _wanted)
            {
                if (wanted.editId != editId) continue;
                if (wanted.shapeKey != shapeKey) return false;
                _measured[editId] = (shapeKey, area);
                return PublishIfDone();
            }
            return false;
        }

        /// <summary>公開している広さ。一度も公開していない編集は null</summary>
        internal float? AreaOf(string editId) =>
            editId != null && _published.TryGetValue(editId, out float area) ? area : (float?)null;

        private bool PublishIfDone()
        {
            if (NextPending() != null) return false;
            bool changed = false;
            foreach (var (editId, _) in _wanted)
            {
                float area = _measured[editId].area;
                if (_published.TryGetValue(editId, out float old) && old == area) continue;
                _published[editId] = area;
                changed = true;
            }
            return changed;
        }

        private static bool RemoveMissing<T>(Dictionary<string, T> values, HashSet<string> ids)
        {
            List<string> gone = null;
            foreach (var key in values.Keys)
            {
                if (!ids.Contains(key)) (gone ?? (gone = new List<string>())).Add(key);
            }
            if (gone == null) return false;
            foreach (var key in gone) values.Remove(key);
            return true;
        }
    }
}
