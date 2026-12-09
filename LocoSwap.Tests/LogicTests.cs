using LocoSwap;
using Xunit;

namespace LocoSwap.Tests
{
    public class LogicTests
    {
        [Fact]
        public void ParseCompletion_KnownValues()
        {
            Assert.Equal(ScenarioDb.ScenarioCompletion.NotCompleted, ScenarioDb.parseCompletion("NotCompleted"));
            Assert.Equal(ScenarioDb.ScenarioCompletion.CompletedSuccessfully, ScenarioDb.parseCompletion("CompletedSuccessfully"));
            Assert.Equal(ScenarioDb.ScenarioCompletion.CompletedFailed, ScenarioDb.parseCompletion("CompletedFailed"));
            Assert.Equal(ScenarioDb.ScenarioCompletion.Unknown, ScenarioDb.parseCompletion("something"));
        }

        [Fact]
        public void DetermineDisplayName_Null_ReturnsEmpty()
        {
            Assert.Equal("", Utilities.DetermineDisplayName(null));
        }
    }
}