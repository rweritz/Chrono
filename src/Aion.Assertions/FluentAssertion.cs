using FluentAssertions;
using FluentAssertions.Execution;

namespace Aion.Assertions;

internal static class FluentAssertion
{
    internal static AndConstraint<TAssertions> Check<TAssertions>(TAssertions assertions, Action check)
    {
        try
        {
            check();
        }
        catch (TimeSeriesAssertionException failure)
        {
            Execute.Assertion.AddPreFormattedFailure(failure.Message);
        }

        return new AndConstraint<TAssertions>(assertions);
    }
}
