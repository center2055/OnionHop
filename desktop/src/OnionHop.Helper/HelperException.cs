using OnionHop.Tunnel;

namespace OnionHop.Helper;

/// <summary>Carries the reason out of a step that could not be done. It becomes the answer to the app.</summary>
internal sealed class HelperException(HelperProblem problem, string detail) : Exception(detail)
{
    public HelperProblem Problem { get; } = problem;
}
