using WindowsFormsApplication1;
using Xunit;

namespace UnitTests
{
    /// <summary>ch:v1.3.73 单输出/双输出统计计数规则回归。</summary>
    public class OutputCountModeTests
    {
        [Fact]
        public void Single_Output_Counts_One_Product()
        {
            int ok, ng;
            OutputCountMode.CountShot(OutputCountMode.Single, true, false, out ok, out ng);
            Assert.Equal(1, ok);
            Assert.Equal(0, ng);
            Assert.Equal(1, OutputCountMode.ProductsPerShot(OutputCountMode.Single));

            OutputCountMode.CountShot(OutputCountMode.Single, false, true, out ok, out ng);
            Assert.Equal(0, ok);
            Assert.Equal(1, ng);
        }

        [Theory]
        [InlineData(true, true, 2, 0)]
        [InlineData(true, false, 1, 1)]
        [InlineData(false, true, 1, 1)]
        [InlineData(false, false, 0, 2)]
        public void Dual_Output_Counts_Two_Products(bool out1Accept, bool out2Accept, int expectedOk, int expectedNg)
        {
            int ok, ng;
            OutputCountMode.CountShot(OutputCountMode.Dual, out1Accept, out2Accept, out ok, out ng);
            Assert.Equal(expectedOk, ok);
            Assert.Equal(expectedNg, ng);
            Assert.Equal(2, OutputCountMode.ProductsPerShot(OutputCountMode.Dual));
            Assert.Equal(2, ok + ng);
        }

        [Fact]
        public void Invalid_Mode_Falls_Back_To_Single()
        {
            Assert.Equal(OutputCountMode.Single, OutputCountMode.Normalize(0));
            Assert.Equal(OutputCountMode.Single, OutputCountMode.Normalize(-1));
            Assert.Equal(OutputCountMode.Single, OutputCountMode.Normalize(99));
            Assert.Equal(1, OutputCountMode.ProductsPerShot(0));
        }
    }
}
