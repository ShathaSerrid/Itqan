using System.Linq;
using NUnit.Framework;

public sealed class PatientCommandParserTests
{
    private static PatientBodyAction[] Actions(string text) =>
        PatientCommandParser.Parse(text).Select(c => c.Action).ToArray();

    [TestCase("Stand up.", PatientBodyAction.Stand)]
    [TestCase("Can you sit down for me please?", PatientBodyAction.Sit)]
    [TestCase("Lie down please.", PatientBodyAction.LieDown)]
    [TestCase("Come here.", PatientBodyAction.ComeHere)]
    [TestCase("Turn around.", PatientBodyAction.Turn)]
    [TestCase("Stop.", PatientBodyAction.Stop)]
    [TestCase("Open your mouth.", PatientBodyAction.OpenMouth)]
    [TestCase("Close your eyes.", PatientBodyAction.CloseEyes)]
    [TestCase("Walk across the room.", PatientBodyAction.WalkToOtherSide)]
    [TestCase("قوم", PatientBodyAction.Stand)]
    [TestCase("اقعد", PatientBodyAction.Sit)]
    [TestCase("افتح فمك", PatientBodyAction.OpenMouth)]
    [TestCase("تعال", PatientBodyAction.ComeHere)]
    public void SingleCommands(string text, PatientBodyAction expected)
    {
        Assert.That(Actions(text), Is.EqualTo(new[] { expected }));
    }

    [Test]
    public void ChainedWalkAndComeBack()
    {
        Assert.That(Actions("Could you please walk to the other side of the room and then come back?"),
            Is.EqualTo(new[] { PatientBodyAction.WalkToOtherSide, PatientBodyAction.ReturnToBed }));
        Assert.That(Actions("I want you to stand up, walk to the door, and then come back and sit down."),
            Is.EqualTo(new[] { PatientBodyAction.Stand, PatientBodyAction.WalkTo, PatientBodyAction.ReturnToBed, PatientBodyAction.Sit }));
        Assert.That(Actions("امش للطرف الثاني من الغرفة ثم ارجع"),
            Is.EqualTo(new[] { PatientBodyAction.WalkToOtherSide, PatientBodyAction.ReturnToBed }));
    }

    [Test]
    public void SidesAndDirections()
    {
        var hand = PatientCommandParser.Parse("Put your left hand up").Single();
        Assert.That(hand.Action, Is.EqualTo(PatientBodyAction.RaiseHand));
        Assert.That(hand.Side, Is.EqualTo(PatientBodySide.Left));

        var leg = PatientCommandParser.Parse("ارفع رجلك اليمين").Single();
        Assert.That(leg.Action, Is.EqualTo(PatientBodyAction.RaiseLeg));
        Assert.That(leg.Side, Is.EqualTo(PatientBodySide.Right));

        Assert.That(PatientCommandParser.Parse("Look at the right").Single().Look, Is.EqualTo(PatientLookDirection.Right));
        Assert.That(PatientCommandParser.Parse("شوف على اليسار").Single().Look, Is.EqualTo(PatientLookDirection.Left));
        Assert.That(PatientCommandParser.Parse("Go to the window").Single().Target, Is.EqualTo("window"));
    }

    [TestCase("Does it hurt when you walk?")]
    [TestCase("Have you been able to walk up the stairs?")]
    [TestCase("Can you show me where the pain is?")]
    [TestCase("Hold out your right hand for the oxygen.")]
    [TestCase("Raise your left index finger.")]
    public void HistoryQuestionsAndOximeterRequestsAreNotBodyCommands(string text)
    {
        Assert.That(PatientCommandParser.Parse(text), Is.Empty);
    }
}
