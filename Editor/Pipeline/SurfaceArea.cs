using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Pipeline
{
    /// <summary>
    /// 範囲に入るメッシュの広さ。マスクの画素を数える作りにしないのは、テクスチャごとに 1 画素が表す広さが違い、
    /// 別のテクスチャの編集どうしを比べられないため
    /// </summary>
    internal static class SurfaceArea
    {
        /// <summary>
        /// 三角形ごとの「面積 × 選ばれ具合」の合計。選ばれ具合は、三角形の中の 4 点（重心と、重心と各頂点の中点）で読んだマスクの平均。
        /// 頂点で読まないのは、頂点が UV の島の縁にあり、範囲の外の画素を拾いやすいため。
        /// マスクは R8 を読み戻したもの（行は下から）。位置は uv × uvScale + uvOffset を 0..1 に丸める（StickerSurface.IsSelected と同じ）。
        /// 番号が頂点の数に足りない三角形は飛ばす。マスクが無い・大きさが合わなければ 0
        /// </summary>
        internal static float Selected(Vector3[] positions, Vector2[] uvs, int[] triangles,
            Vector2 uvScale, Vector2 uvOffset, byte[] mask, int width, int height)
        {
            if (positions == null || uvs == null || triangles == null) return 0f;
            if (mask == null || width <= 0 || height <= 0 || mask.Length < width * height) return 0f;
            int vertexCount = Mathf.Min(positions.Length, uvs.Length);
            float total = 0f;
            for (int i = 0; i + 2 < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                if (a < 0 || b < 0 || c < 0 || a >= vertexCount || b >= vertexCount || c >= vertexCount) continue;
                float area = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]).magnitude * 0.5f;
                if (area <= 0f) continue;
                Vector2 uvA = uvs[a], uvB = uvs[b], uvC = uvs[c];
                Vector2 center = (uvA + uvB + uvC) / 3f;
                int sum = Read(mask, width, height, center, uvScale, uvOffset)
                    + Read(mask, width, height, (center + uvA) * 0.5f, uvScale, uvOffset)
                    + Read(mask, width, height, (center + uvB) * 0.5f, uvScale, uvOffset)
                    + Read(mask, width, height, (center + uvC) * 0.5f, uvScale, uvOffset);
                total += area * (sum / (4f * 255f));
            }
            return total;
        }

        private static int Read(byte[] mask, int width, int height, Vector2 uv, Vector2 uvScale, Vector2 uvOffset)
        {
            int x = Mathf.Clamp(Mathf.FloorToInt((uv.x * uvScale.x + uvOffset.x) * width), 0, width - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt((uv.y * uvScale.y + uvOffset.y) * height), 0, height - 1);
            return mask[y * width + x];
        }
    }
}
