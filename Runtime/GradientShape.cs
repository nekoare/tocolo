namespace Nekoare.ClickRecolor
{
    /// <summary>グラデーションの混ぜ具合の決め方</summary>
    public enum GradientShape
    {
        /// <summary>Scene の箱の Y 軸に沿って混ぜる</summary>
        Box = 0,
        /// <summary>毛先（房の中でてっぺんから一番遠い所）からの面に沿った距離で混ぜる。毛先が色 2</summary>
        Tips = 1,
    }

    /// <summary>毛先からのグラデーションで、房のどこを毛先とするかの決め方</summary>
    public enum GradientTipMode
    {
        /// <summary>てっぺん（点）から一番遠い所。頭から四方へ広がる髪全体に向く</summary>
        Top = 0,
        /// <summary>向き（矢印）へ一番進んだ所。耳・しっぽのように 1 方向へ伸びるパーツに向く</summary>
        Direction = 1,
    }
}
