using HelveticRolls.Core.Common;

namespace HelveticRolls.Core.Tests;

public class ResultTests
{
    [Fact]
    public void ResultCarriesEitherTheValueOrTheOriginalDiagnostic()
    {
        var success = Result<int>.Success(0);
        Assert.True(success.IsSuccess);
        Assert.Null(success.Error);
        Assert.Equal(0, success.Value);

        var error = new ValidationError("invalid_value", "数值无效。", "stats.value");
        var failure = Result<int>.Failure(error);
        Assert.False(failure.IsSuccess);
        Assert.Same(error, failure.Error);
        Assert.Throws<InvalidOperationException>(() => failure.Value);
    }
}
