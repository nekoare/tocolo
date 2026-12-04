namespace Nekoare.ClickRecolor
{
    /// <summary>「このパーツだけ」で分けたパーツのテクスチャの大きさ（元テクスチャの何分の 1 か。値が割る数）</summary>
    public enum SplitTextureScale
    {
        /// <summary>元と同じ大きさ</summary>
        Full = 1,
        /// <summary>縦横 1/2（容量 1/4）</summary>
        Half = 2,
        /// <summary>縦横 1/4（容量 1/16）</summary>
        Quarter = 4,
    }
}
