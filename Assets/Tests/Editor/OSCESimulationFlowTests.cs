using System.Reflection;
using Convai.Domain.DomainEvents.Session;
using NUnit.Framework;

public sealed class OSCESimulationFlowTests
{
    [Test]
    public void ConnectingRecovery_IsBoundedAndStartsOnlyAfterTimeout()
    {
        MethodInfo method = typeof(OSCESimulationFlow).GetMethod(
            "IsConnectingRecoveryDue",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.That(method, Is.Not.Null);

        bool Invoke(SessionState state, float startedAt, float now, float timeout,
                    bool inProgress, int attempts, int maximum) =>
            (bool)method.Invoke(null, new object[]
            {
                state, startedAt, now, timeout, inProgress, attempts, maximum
            });

        Assert.That(Invoke(SessionState.Connecting, 10f, 44.9f, 35f, false, 0, 2), Is.False);
        Assert.That(Invoke(SessionState.Connecting, 10f, 45f, 35f, false, 0, 2), Is.True);
        Assert.That(Invoke(SessionState.Connected, 10f, 60f, 35f, false, 0, 2), Is.False);
        Assert.That(Invoke(SessionState.Connecting, 10f, 60f, 35f, true, 0, 2), Is.False);
        Assert.That(Invoke(SessionState.Connecting, 10f, 60f, 35f, false, 2, 2), Is.False);
    }
}
