namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    internal enum ColorBarDestinationKind
    {
        /// <summary>今の編集が無い</summary>
        NoEdit,
        /// <summary>今の編集がお手本に合わせる編集（色を指定する欄が無い）</summary>
        MatchMode,
        Color1,
        Color2,
        Mid,
    }

    /// <summary>
    /// 色バーの色見本を押したとき、色を入れられるか（入れられないならその理由）と、どこに入るか。
    /// 書き込み先（target）を引数で受けるのは、色パネルが SessionState に覚えている値を読まずに済ませ、判定だけを確かめられるようにするため
    /// </summary>
    internal readonly struct ColorBarDestination
    {
        internal readonly ColorBarDestinationKind kind;

        private ColorBarDestination(ColorBarDestinationKind kind)
        {
            this.kind = kind;
        }

        internal bool CanApply =>
            kind == ColorBarDestinationKind.Color1 || kind == ColorBarDestinationKind.Color2 || kind == ColorBarDestinationKind.Mid;

        internal static ColorBarDestination Resolve(RecolorEdit edit, GradientTarget target)
        {
            if (edit == null) return new ColorBarDestination(ColorBarDestinationKind.NoEdit);
            if (edit.matchEnabled) return new ColorBarDestination(ColorBarDestinationKind.MatchMode);
            if (target.MidIndex >= 0) return new ColorBarDestination(ColorBarDestinationKind.Mid);
            return new ColorBarDestination(target.IsEnd ? ColorBarDestinationKind.Color2 : ColorBarDestinationKind.Color1);
        }
    }
}
