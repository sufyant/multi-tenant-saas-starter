namespace Api.IntegrationTests.Fixtures;

// How long a test waits for the messages it caused (ApiFactory.TrackingTimeout). A runner with fewer cores sets more seconds in
// API_TESTS_TRACKING_TIMEOUT_SECONDS (X11); without the variable, a test waits 30 seconds.
public sealed class TrackingTimeoutTests
{
    [Theory]
    [InlineData(null, 30)]
    [InlineData("", 30)]
    [InlineData("60", 60)]
    public void TrackingTimeoutOf_TheVariable_IsItsSecondsOrThirty(string? seconds, int expected)
    {
        ApiFactory.TrackingTimeoutOf(seconds).ShouldBe(TimeSpan.FromSeconds(expected));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("1m")]
    public void TrackingTimeoutOf_NoWholeNumberOverZero_IsRefused(string seconds)
    {
        Should.Throw<InvalidOperationException>(() => ApiFactory.TrackingTimeoutOf(seconds)).Message.ShouldContain("API_TESTS_TRACKING_TIMEOUT_SECONDS");
    }
}
