namespace WindowsFormsApplication1
{
    /// <summary>
    /// ch:v1.3.73 统计计数模式：
    ///   单输出（Single）= 每次拍照 1 个产品，仅按 Output（输出1）判定 OK/NG；
    ///   双输出（Dual）  = 每次拍照 2 个产品，Output（输出1）与 Output1（输出2）各自判定，
    ///                    每个 Accept 计 1 个 OK，非 Accept 计 1 个 NG，总数固定 +2。
    /// </summary>
    public static class OutputCountMode
    {
        public const int Single = 1;
        public const int Dual = 2;

        /// <summary>非法值一律回退单输出，保证旧配置/缺键行为不变。</summary>
        public static int Normalize(int mode)
        {
            return mode == Dual ? Dual : Single;
        }

        /// <summary>每次拍照计入的产品总数：单输出 1，双输出 2。</summary>
        public static int ProductsPerShot(int mode)
        {
            return Normalize(mode) == Dual ? 2 : 1;
        }

        /// <summary>
        /// 计算一次拍照的 OK/NG 产品数。
        /// 单输出：只看 output1Accept；双输出：Output 与 Output1 各自独立判定。
        /// </summary>
        public static void CountShot(int mode, bool output1Accept, bool output2Accept, out int okCount, out int ngCount)
        {
            if (Normalize(mode) == Dual)
            {
                okCount = (output1Accept ? 1 : 0) + (output2Accept ? 1 : 0);
                ngCount = 2 - okCount;
            }
            else
            {
                okCount = output1Accept ? 1 : 0;
                ngCount = output1Accept ? 0 : 1;
            }
        }
    }
}
