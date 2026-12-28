using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>What the student asked the patient's body to do.</summary>
public enum PatientBodyAction
{
    Stand,
    /// <summary>Arabic "قف / وقف": stop if walking, otherwise stand up.</summary>
    StandOrStop,
    Sit,
    LieDown,
    Stop,
    WalkTo,
    WalkToOtherSide,
    WalkAround,
    WalkRelative,
    ComeHere,
    ReturnToBed,
    Turn,
    FacePlayer,
    RaiseHand,
    LowerHand,
    Look,
    Nod,
    ShakeHead,
    OpenMouth,
    CloseMouth,
    TongueOut,
    CloseEyes,
    OpenEyes,
    RaiseLeg,
    LowerLeg,
    Relax
}

public enum PatientBodySide { Unspecified, Left, Right, Both }

public enum PatientLookDirection { Left, Right, Up, Down, Forward, AtPlayer }

public enum PatientRelativeDirection { Forward, Back, Left, Right }

/// <summary>One parsed body command. Distances are metres, angles are degrees.</summary>
public struct PatientBodyCommand
{
    public PatientBodyAction Action;
    public PatientBodySide Side;
    public PatientLookDirection Look;
    public PatientRelativeDirection Direction;
    /// <summary>Spoken destination for <see cref="PatientBodyAction.WalkTo"/>, e.g. "door".</summary>
    public string Target;
    public float Distance;
    /// <summary>Positive turns to the patient's right, negative to the left.</summary>
    public float TurnDegrees;

    public PatientBodyCommand(PatientBodyAction action) : this()
    {
        Action = action;
    }

    public bool IsGesture =>
        Action == PatientBodyAction.RaiseHand || Action == PatientBodyAction.LowerHand ||
        Action == PatientBodyAction.Look || Action == PatientBodyAction.Nod ||
        Action == PatientBodyAction.ShakeHead || Action == PatientBodyAction.OpenMouth ||
        Action == PatientBodyAction.CloseMouth || Action == PatientBodyAction.TongueOut ||
        Action == PatientBodyAction.CloseEyes || Action == PatientBodyAction.OpenEyes ||
        Action == PatientBodyAction.RaiseLeg || Action == PatientBodyAction.LowerLeg ||
        Action == PatientBodyAction.Relax;

    public override string ToString()
    {
        var text = new StringBuilder(Action.ToString());
        if (Side != PatientBodySide.Unspecified) text.Append(' ').Append(Side);
        if (Action == PatientBodyAction.Look) text.Append(' ').Append(Look);
        if (Action == PatientBodyAction.WalkRelative)
            text.Append(' ').Append(Direction).Append(' ').Append(Distance.ToString("0.##", CultureInfo.InvariantCulture));
        if (Action == PatientBodyAction.Turn)
            text.Append(' ').Append(TurnDegrees.ToString("0", CultureInfo.InvariantCulture));
        if (!string.IsNullOrEmpty(Target)) text.Append(" '").Append(Target).Append('\'');
        return text.ToString();
    }
}

/// <summary>
/// Turns the student's final transcript into body commands for the virtual patient.
/// English and Arabic (MSA + Gulf). Clauses chained with "then", "and then", commas,
/// "ثم", "وبعدين" … are returned in order, so "walk to the door and then come back"
/// becomes [WalkTo door, ReturnToBed]. Commands must start the clause (after polite
/// openers like "can you", "please", "ممكن"), which keeps history questions such as
/// "does it hurt when you walk?" from moving the patient.
/// Pure C# with no UnityEngine dependency so it can be unit-tested anywhere.
/// </summary>
public static class PatientCommandParser
{
    public const float StepLength = 0.45f;
    public const float DefaultRelativeDistance = 1f;
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // ---------- normalisation ----------
    private static readonly Regex ArabicDiacritics = new Regex(@"[ؐ-ًؚ-ٰٟۖ-ۭـ]", Options);
    private static readonly Regex NonWord = new Regex(@"[^\p{L}\p{Nd}' ]+", Options);
    private static readonly Regex Spaces = new Regex(@"\s+", Options);

    /// <summary>Regex whose Arabic literals are normalised the same way as the transcript.</summary>
    private static Regex R(string pattern, RegexOptions options = Options) => new Regex(NormalizeLetters(pattern), options);
    private static bool IsMatchN(string text, string pattern) => Regex.IsMatch(text, NormalizeLetters(pattern), Options);

    // ---------- clause splitting ----------
    private static readonly Regex Punctuation = R(@"[,;!?؟،.:…]+", Options);
    private static readonly Regex EnglishConnector = R(
        @"\b(?:and\s+then|and\s+after\s+that|after\s+that|afterwards|then|once\s+you(?:'re|\s+are)\s+there|when\s+you(?:'re|\s+are)\s+(?:there|done))\b",
        Options);
    private static readonly Regex AndBeforeVerb = R(
        @"\band\b(?=\s+(?:(?:then|please|also|now)\s+)*(?:come|go|walk|turn|sit|stand|look|raise|lift|put|open|close|shut|lie|lay|return|head|move|step|lower|stop|nod|shake|face|get|say|stick|bend|straighten|kick|relax|take|hold|drop|rest|bring|glance|approach|wait|stay|show)\b)",
        Options);
    private static readonly Regex RunOnCommand = R(
        @"(?<=\b(?:hands?|arms?|legs?|knees?|foot|feet|head|mouth|eyes|bed|here|there|down|up|back|left|right|please|me|door|room|window)\s)(?=(?:(?:now|please)\s+)?(?:raise|lift|lower|lie\s+down|lay\s+down|sit\s+(?:up|down)|stand\s+up|walk|come\s+(?:back|here)|go\s+(?:to|there|back)|turn\s+(?:around|left|right|your)|look\s+(?:left|right|up|down|at)|open\s+your|close\s+your|put\s+(?:your|back|down)|bend\s+your|sleep|nod|shake\s+your)\b)",
        Options);
    private static readonly Regex ArabicConnector = R(
        @"(?:^|\s)(?:ثم|وبعدين|بعدين|وبعدها|بعدها|وبعد\s+كذا|بعد\s+كذا|وبعد\s+ذلك|بعد\s+ذلك|وبعد\s+هذا|بعد\s+هذا)(?=\s|$)",
        Options);
    private static readonly Regex ArabicAndVerb = R(
        @"\s+(?=و(?:ارجع|رجع|تعال|تعالي|اقعد|اجلس|قوم|قم|ارفع|نزل|انزل|افتح|سكر|غمض|طالع|شوف|لف|امش|امشي|روح|استلق|تمدد|انسدح|طلع|قرب|التفت|دير|هز|تمشى|تمشي|وقف)(?:\s|$|ي|ه|ك))",
        Options);


    private static readonly Regex PoliteOpener = R(
        @"^(?:(?:ok|okay|alright|all right|right(?!\s+(?:leg|hand|arm|foot|knee))|now|please|so|and|also|then|sir|good|great|perfect|thank you|thanks|very good|well|hey|um|uh|erm|mr \S+|mister \S+|derek|لو سمحت|من فضلك|ممكن|يا ريت|ياريت|طيب|زين|الحين|خلاص|اوكي|اوك|يلا|يا عمي|عمي|يا حاج|حاج|بليز|تكفى|يا|اذا سمحت|عفوا|ممكن تسوي|ممكن لو سمحت|ابيك|ابغاك|ابيك تسوي|ابغاك|اريدك|اريدك ان|ابي منك|ابغى منك)\s+)*" +
        @"(?:(?:can|could|would|will) you(?: please)?(?: try to| try and)?\s+|i(?:'d| would)? (?:need|want|like) you to\s+|what i(?:'d| would)? (?:like|want|need) is (?:for )?you to\s+|i'm going to ask you to\s+|i am going to ask you to\s+|i'll ask you to\s+|(?:let's|lets) see you\s+|let's\s+|lets\s+|let me see you\s+|go ahead and\s+|try to\s+|try and\s+|you can\s+|you may\s+|for me\s+|just\s+)?" +
        @"(?:please\s+|just\s+)*",
        Options);
    private static readonly Regex TrailingFiller = R(
        @"(?:\s+(?:please|for me|now|sir|slowly|carefully|gently|for a (?:moment|second|bit|minute)|a (?:little|bit|little bit)|okay|ok|thank you|thanks|if you can|if you could|again|right now|for us|لو سمحت|من فضلك|شوي|شوية|شويه|بشويش|الحين|يا عمي|يا حاج|بليز))+$",
        Options);

    // ---------- body-part words ----------
    private const string Determiners = @"(?:(?:your|the|his|one|a|both|both of your|both your|of your|each)\s+)*";
    private const string SideWord = @"(?:(?:left|right)\s+)?";
    private const string HandWord = @"(?:hands?|arms?)";
    private const string LegWord = @"(?:legs?|knees?|foot|feet)";
    private const string ArHand = @"(?:ال)?(?:يد|ايد|ذراع|دراع)\S*";
    private const string ArLeg = @"(?:ال)?(?:رجل|ريل|ساق|قدم|رجول|ريول)\S*";

    private static readonly Regex OximeterWords = R(
        @"\b(?:fingers?|oxygen|saturation|spo2|sats|pulse ox\w*|oximeter|اصبع\S*|صبع\S*|اوكسجين|الاكسجين)\b|\b(?:hold|stick|put|give|offer|extend|show|present)\s+(?:me\s+)?" + Determiners + SideWord + HandWord + @"\s+(?:out|forward|over|to me)\b|\b(?:give|offer|show|present|extend|need)\s+(?:me\s+)?" + Determiners + SideWord + HandWord,
        Options);

    // ---------- gestures ----------
    private static readonly Regex[] RaiseHand =
    {
        R(@"^(?:raise|rise|race|rays|lift|stretch|reach)\s+(?:up\s+)?" + Determiners + SideWord + HandWord + @"\b", Options),
        R(@"^(?:put|hold|stick|throw|bring|get|move)\s+(?:up\s+)?" + Determiners + SideWord + HandWord + @"\s+(?:up|above\s+your\s+head|over\s+your\s+head|in\s+the\s+air|high|up\s+high|straight\s+up|to\s+the\s+ceiling|towards\s+the\s+ceiling)\b", Options),
        R(@"^(?:put|hold|stick|throw|bring|get)\s+up\s+" + Determiners + SideWord + HandWord + @"\b", Options),
        R(@"^" + Determiners + SideWord + HandWord + @"\s+up\b", Options),
        R(@"^reach\s+(?:up|for\s+the\s+(?:ceiling|sky))\b", Options),
        R(@"^و?(?:ارفع|رفع|ارفعي|ارفعلي|ارفعيلي|شيل|شيلي|طلع|اطلع)\s+" + ArHand, Options),
        R(@"^" + ArHand + @"\s+(?:فوق|لفوق)", Options),
    };
    private static readonly Regex[] LowerHand =
    {
        R(@"^(?:lower|drop|relax|rest|put\s+down|bring\s+down|take\s+down)\s+" + Determiners + SideWord + HandWord + @"\b", Options),
        R(@"^(?:put|bring|take|get|move|let|set)\s+" + Determiners + SideWord + HandWord + @"\s+(?:go\s+)?(?:back(?:\s+down)?|down|to\s+(?:your|the)\s+sides?|on\s+your\s+(?:lap|side|knees?|legs?))\b", Options),
        R(@"^(?:put|bring|take|get|move|return)\s+back\s+" + Determiners + SideWord + HandWord + @"\b", Options),
        R(@"^return\s+" + Determiners + SideWord + HandWord + @"\b", Options),
        R(@"^" + Determiners + SideWord + HandWord + @"\s+down\b", Options),
        R(@"^و?(?:نزل|انزل|نزلي|نزلها|طيح|حط)\s+" + ArHand, Options),
    };
    private static readonly Regex[] RaiseLeg =
    {
        R(@"^(?:raise|rise|race|rays|lift|bend|straighten|extend|kick|stretch(?:\s+out)?|bring\s+up|hold\s+up|put\s+up|move)\s+(?:up\s+|out\s+)?" + Determiners + SideWord + LegWord + @"\b", Options),
        R(@"^(?:put|hold|bring|get)\s+" + Determiners + SideWord + LegWord + @"\s+(?:up|out|in\s+the\s+air|straight)\b", Options),
        R(@"^" + Determiners + SideWord + @"(?:legs?|knees?)\s+up\b", Options),
        R(@"^و?(?:ارفع|رفع|ارفعي|شيل|شيلي|مد|مدد|مدي|عدل|اثني|ثني)\s+" + ArLeg, Options),
    };
    private static readonly Regex[] LowerLeg =
    {
        R(@"^(?:lower|drop|relax|rest|put\s+down|bring\s+down)\s+" + Determiners + SideWord + LegWord + @"\b", Options),
        R(@"^(?:put|bring|take|get|move|let|set)\s+" + Determiners + SideWord + LegWord + @"\s+(?:go\s+)?(?:back(?:\s+down)?|down)\b", Options),
        R(@"^(?:put|bring|take|get|move|return)\s+back\s+" + Determiners + SideWord + LegWord + @"\b", Options),
        R(@"^" + Determiners + SideWord + LegWord + @"\s+down\b", Options),
        R(@"^و?(?:نزل|انزل|نزلي|رجع|ارجع)\s+" + ArLeg, Options),
    };

    private static readonly Regex LookAtPlayer = R(
        @"^(?:look|glance|keep looking)\s+(?:back\s+)?(?:at\s+me|at\s+my\s+face|towards?\s+me|this\s+way|here|at\s+the\s+doctor)\b|^eyes\s+on\s+me\b|^و?(?:طالع|شوف|انظر|بص|ناظر)(?:(?:ني|لي)(?:\s|$)|\s+(?:علي|على|فيني|في\s*وجهي|عندي|هني|هنا)$)",
        Options);
    private static readonly Regex LookDirection = R(
        @"^(?:look|glance|turn\s+(?:your\s+)?(?:head|face|neck)|move\s+(?:your\s+)?(?:head|neck)|rotate\s+(?:your\s+)?(?:head|neck)|tilt\s+(?:your\s+)?(?:head|neck)|look\s+over)\s+(?:over\s+)?(?:to\s+|towards?\s+|at\s+|on\s+)?(?:the\s+|your\s+)?(left|right|up|upwards|down|downwards|straight(?:\s+ahead)?|ahead|forward|front|ceiling|sky|floor|ground)\b",
        Options);
    private static readonly Regex ArabicLook = R(
        @"^و?(?:طالع|شوف|انظر|بص|ناظر|التفت|لف\s+راسك|دير\s+راسك|حرك\s+راسك|لف\s+وجهك|دير\s+وجهك|ميل\s+راسك)\s*(?:على|الى|ع|صوب|جهه|لجهه|ناحيه|لناحيه|لل|ل|عال|فوق\s+عند)?\s*(?:ال)?(يمين|يمينك|يسار|يسارك|شمال|شمالك|فوق|لفوق|تحت|لتحت|قدام|جدام|السقف|سقف|الارض|ارض|قدامك)(?:\s|$)",
        Options);

    private static readonly Regex Nod = R(
        @"^(?:nod(?:\s+your\s+head)?|nod\s+yes|say\s+yes\s+with\s+your\s+head)\b|^و?(?:هز\s+راسك|حرك\s+راسك\s+فوق\s+وتحت)(?:\s|$)", Options);
    private static readonly Regex ShakeHead = R(
        @"^(?:shake\s+(?:your\s+)?head|say\s+no\s+with\s+your\s+head)\b|^و?(?:هز\s+راسك\s+يمين\s+ويسار|حرك\s+راسك\s+يمين\s+ويسار)(?:\s|$)", Options);

    private static readonly Regex OpenMouth = R(
        @"^(?:open|opening)\s+(?:up\s+)?(?:(?:your|the)\s+)?mouth\b|^open\s+(?:up|wide)\b|^say\s+a+h*\b|^say\s+ah+\b|^و?(?:افتح|فتح|افتحي|فتحي)\s+(?:ال)?(?:فم|ثم|حلق)\S*|^و?(?:قول|قل|قولي)\s+ا+\S*(?:\s|$)",
        Options);
    private static readonly Regex CloseMouth = R(
        @"^(?:close|shut)\s+(?:(?:your|the)\s+)?mouth\b|^و?(?:سكر|اقفل|قفل|سد|سدي|سكري|سكّر)\s+(?:ال)?(?:فم|ثم)\S*", Options);
    private static readonly Regex TongueOut = R(
        @"^(?:stick|put|show|poke)\s+(?:out\s+)?(?:(?:your|the)\s+)?tongue\b|^tongue\s+out\b|^و?(?:طلع|اطلع|طلعي|مد|مدي|خرج)\s+(?:ال)?لسان\S*", Options);
    private static readonly Regex CloseEyes = R(
        @"^(?:close|shut)\s+(?:(?:your|both|both of your)\s+)*eyes\b|^و?(?:غمض|غمضي|سكر|اقفل|سكري)\s+(?:ال)?(?:عيون|عين)\S*", Options);
    private static readonly Regex OpenEyes = R(
        @"^open\s+(?:(?:your|both|both of your)\s+)*eyes\b|^و?(?:افتح|فتح|افتحي)\s+(?:ال)?(?:عيون|عين)\S*", Options);
    private static readonly Regex Relax = R(
        @"^(?:relax|rest|at ease|as you were|back to normal|go back to normal|normal position|you can relax|relax now|that's (?:good|fine|enough|it)|ok that's (?:good|fine|enough)|ارتاح|ارتاحي|استرخي|استرخ|ريح|ريحي|خلاص ارتاح)$",
        Options);

    // ---------- posture ----------
    private static readonly Regex StandStill = R(
        @"^(?:stand\s+(?:still|there|here|right\s+there|where\s+you\s+are)|stay(?:\s+(?:there|here|still|where\s+you\s+are|put))?|wait(?:\s+(?:there|here))?|stop(?:\s+(?:there|walking|moving|here|now|right\s+there))?|freeze|halt|hold\s+on|hold\s+it|don't\s+move|don't\s+walk)$|^و?(?:وقف\s+مكانك|قف\s+مكانك|اثبت|استنى|استني|انتظر|خلك\s+مكانك|ظل\s+مكانك|لا\s+تتحرك|بس\s+وقف|وقف\s+هني|وقف\s+هنا)(?:\s|$)",
        Options);
    private static readonly Regex ArabicStandOrStop = R(@"^(?:وقف|قف|اوقف|توقف|اوقفي|وقفي)$", Options);
    private static readonly Regex Stand = R(
        @"^(?:stand(?:\s+up)?|get\s+up|rise|get\s+(?:out\s+of|off|off\s+of|down\s+from)\s+(?:the\s+|your\s+)?bed|come\s+(?:off|down\s+from)\s+(?:the\s+)?bed|hop\s+off\s+(?:the\s+)?bed|step\s+(?:off|down\s+from)\s+(?:the\s+)?bed|get\s+on\s+your\s+feet|on\s+your\s+feet|get\s+yourself\s+up|stand\s+on\s+your\s+feet)\b|^و?(?:قوم|قم|قومي|انهض|انهضي|اوقف\s+على\s+حيلك|قوم\s+واقف|نزل\s+من\s+السرير|انزل\s+من\s+السرير)(?:\s|$)",
        Options);
    private static readonly Regex Sit = R(
        @"^(?:sit|have\s+a\s+seat|take\s+a\s+seat|be\s+seated|get\s+back\s+on\s+(?:the|your)\s+bed|sit\s+back\s+down)\b|^و?(?:اجلس|اجلسي|اقعد|اقعدي|تفضل\s+اقعد|تفضل\s+اجلس|اعتدل)(?:\s|$)",
        Options);
    private static readonly Regex LieDown = R(
        @"^(?:(?:lie|lay)\s+(?:yourself\s+)?(?:back\s+)?(?:down|flat|on\s+(?:the|your)\s+(?:bed|back))|lie\s+back|lay\s+back|(?:get|go|climb|hop)\s+(?:back\s+)?(?:in|into|onto|on)\s+(?:the\s+|your\s+)?bed|go\s+to\s+bed|sleep\s+on\s+(?:the|your)\s+bed|sleep)\b|^و?(?:استلق|استلقي|تمدد|تمددي|انسدح|انسدحي|انبطح|نام\s+(?:ع|على|عال)\s*(?:ال)?سرير|نامي\s+(?:ع|على|عال)\s*(?:ال)?سرير)\S*(?:\s|$)",
        Options);

    // ---------- walking ----------
    private static readonly Regex StepBack = R(
        @"^(?:step|move|walk|go)\s+back(?:wards?)?(?:\s+(?:a\s+(?:little|bit|step)|one\s+step|a\s+few\s+steps))?$|^back\s+up\b|^take\s+(?:a\s+|one\s+)?step\s+back|^و?(?:ارجع|رجع|امش|امشي|تحرك)\s+(?:ل|لل)?(?:ورا|الورا|خلف|الخلف|لورا)(?:\s|$)",
        Options);
    private static readonly Regex ReturnToBed = R(
        @"^(?:(?:come|go|walk|head|get|move|make\s+your\s+way)\s+back(?!wards?\b)(?:\s+(?:here|to\s+(?:the\s+|your\s+)?(?:bed|place|spot|seat|start|chair|where\s+you\s+were)|over\s+here|now))?|return(?:\s+to\s+(?:the\s+|your\s+)?(?:bed|place|spot|seat|start))?|back\s+to\s+(?:the\s+|your\s+)?(?:bed|place|seat|spot)|go\s+to\s+your\s+(?:place|seat|spot))\b|^و?(?:ارجع|رجع|ارجعي|ارجعلي|عود|رجعي)(?:\s|$)",
        Options);
    private static readonly Regex ComeHere = R(
        @"^(?:(?:come|walk|step|move|get|head)\s+(?:over\s+)?(?:here|to\s+me|towards?\s+me|closer|nearer|this\s+way|over\s+here|over\s+to\s+me|over)|approach(?:\s+me)?|come)$|^(?:come|walk|step|move)\s+(?:over\s+)?(?:here|to\s+me|towards?\s+me|closer|this\s+way)\b|^و?(?:تعال|تعالي|تعالى|قرب|قربي|اقترب|قربلي|تقرب|تعال\s+هني|تعال\s+هنا)(?:\s|$)",
        Options);
    private static readonly Regex OtherSidePhrase = R(
        @"\b(?:(?:other|opposite|far|another)\s+(?:side|end|corner|wall)|across\s+(?:the\s+)?room|end\s+of\s+the\s+room|far\s+side|corner\s+of\s+the\s+room|other\s+part\s+of\s+the\s+room)\b|(?:الطرف|الجهه|الصوب|الناحيه|الجنب|الركن|طرف|جهه|ناحيه)\s+(?:الثاني|الثانيه|الاخر|الاخري|المقابل|الثاني\s+من)|اخر\s+(?:ال)?(?:غرفه|حجره|غرفة)|(?:الغرفه|الغرفة)\s+الثانيه",
        Options);
    private static readonly Regex GoThere = R(
        @"^(?:go|walk|move|head|get|step)\s+(?:over\s+)?(?:there|away|that\s+way|over\s+there)$|^و?(?:روح|امش|امشي|روحي)\s+(?:هناك|هناكه|غاد)$",
        Options);
    private static readonly Regex WalkVerb = R(
        @"^(?:walk|go|move|head|cross|get|make\s+your\s+way|step|stroll|run)\b|^و?(?:امش|امشي|روح|روحي|اذهب|توجه|تمشى|تمشي|اتمشى|سير|تحرك|انتقل)(?:\s|$)",
        Options);
    private static readonly Regex WalkAround = R(
        @"^(?:(?:walk|stroll|go|move)\s+(?:a\s+(?:little\s+|bit\s+)?)?(?:around|about|round)(?:\s+(?:the|this)\s+room)?|(?:take|go\s+for|have)\s+a\s+(?:short\s+|little\s+|quick\s+|small\s+)?walk(?:\s+around(?:\s+the\s+room)?)?|(?:walk|go)\s+(?:a\s+)?lap)\b|^و?(?:امش|امشي|تمشى|تمشي|اتمشى|لف|لفي|دور|دوري)\s+(?:شوي\s+|شويه\s+|شوية\s+)?(?:في|ف|بال|داخل)\s*(?:ال)?(?:غرفه|حجره|غرفة|مكان)\S*",
        Options);
    private static readonly Regex WalkGeneric = R(
        @"^(?:walk|start\s+walking|keep\s+walking|walk\s+for\s+me|walk\s+(?:a\s+(?:little|bit)|a\s+few\s+steps|normally|slowly|forward\s+a\s+bit)|show\s+me\s+(?:how\s+)?you\s+walk|(?:let\s+me\s+)?see\s+you\s+walk|show\s+me\s+your\s+walk(?:ing)?)$|^و?(?:امش|امشي|تمشى|تمشي|اتمشى|امش\s+شوي|امشي\s+شوي|تمشى\s+شوي|خلني\s+اشوفك\s+تمشي|ورني\s+كيف\s+تمشي)$",
        Options);
    private static readonly Regex WalkRelative = R(
        @"^(?:walk|go|move|step|take)\s+(?:(\S+)\s+(?:small\s+|big\s+)?(?:steps?|meters?|metres?|paces?|m)\s+)?(forwards?|ahead|straight(?:\s+ahead)?|back(?:wards?)?|to\s+(?:the|your)\s+(?:left|right)|left|right|aside|sideways)\b",
        Options);
    private static readonly Regex TakeSteps = R(
        @"^take\s+(\S+)\s+(?:small\s+|big\s+|little\s+)?(?:steps?|paces?)(?:\s+(forwards?|ahead|back(?:wards?)?|to\s+(?:the|your)\s+(?:left|right)|left|right))?\b",
        Options);
    private static readonly Regex ArabicRelative = R(
        @"^و?(?:امش|امشي|روح|تحرك|تقدم|تمشى|تمشي)\s+(?:(\S+)\s+(?=(?:خطوه|خطوات|متر|امتار)(?:\s|$)))?(?:(?:خطوه|خطوات|خطوتين|متر|امتار|مترين)\s+)?(?:ل|لل|على|ع|الى)?\s*(?:ال)?(قدام|جدام|ورا|خلف|يمين|يسار|شمال)(?:\s|$)|^و?(تقدم|تقدمي)(?:\s|$)",
        Options);
    private static readonly Regex NamedTarget = R(
        @"^(?:walk|go|move|head|step|make\s+your\s+way|get|stroll)\s+(?:over\s+)?(?:to|towards?|near|by|up\s+to|over\s+to|next\s+to|in\s+front\s+of|closer\s+to)\s+(?:the\s+|that\s+|this\s+|your\s+)?(.+)$",
        Options);
    private static readonly Regex ArabicNamedTarget = R(
        @"^و?(?:امش|امشي|روح|روحي|اذهب|توجه|تمشى|تمشي|سير|قرب)\s+(?:الى\s+|إلى\s+|عند\s+|صوب\s+|ناحيه\s+|جهه\s+|حق\s+|على\s+|جنب\s+|يم\s+|لين\s+|للين\s+)?(.+)$",
        Options);
    private static readonly Regex Turn = R(
        @"^(?:turn|spin|rotate|swing)\s+(?:yourself\s+|your\s+body\s+|your\s+whole\s+body\s+)?(?:back\s+)?(around|back|left|right|to\s+(?:the|your)\s+(?:left|right)|towards?\s+me|to\s+face\s+me|and\s+face\s+me)\b|^(?:face\s+(?:me|towards\s+me|this\s+way|the\s+doctor)|about\s+turn|turn\s+around)\b",
        Options);
    private static readonly Regex ArabicTurn = R(
        @"^و?(?:لف|لفي|استدر|استديري|دور|دوري|التف|التفت\s+بجسمك|دير\s+جسمك|دير\s+وجهك)\s*(?:ل|على|ع|لل|الى|صوب)?\s*(?:ال)?(يمين|يسار|شمال|ورا|خلف|كامل|علي|لي|ني)?(?:\s|$)",
        Options);

    private static readonly Dictionary<string, int> NumberWords = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        { "a", 1 }, { "an", 1 }, { "one", 1 }, { "single", 1 }, { "two", 2 }, { "couple", 2 }, { "three", 3 },
        { "few", 3 }, { "four", 4 }, { "five", 5 }, { "six", 6 }, { "seven", 7 }, { "eight", 8 },
        { "nine", 9 }, { "ten", 10 }, { "واحد", 1 }, { "وحده", 1 }, { "خطوه", 1 }, { "اثنين", 2 }, { "ثنتين", 2 },
        { "خطوتين", 2 }, { "مترين", 2 }, { "ثلاث", 3 }, { "ثلاثه", 3 }, { "اربع", 4 }, { "اربعه", 4 }, { "خمس", 5 }, { "خمسه", 5 }
    };

    /// <summary>Parses a transcript. Returns an empty list when nothing is a body command.</summary>
    public static List<PatientBodyCommand> Parse(string transcript)
    {
        var commands = new List<PatientBodyCommand>();
        if (string.IsNullOrWhiteSpace(transcript))
            return commands;

        foreach (string clause in SplitClauses(transcript))
            if (TryParseClause(clause, out PatientBodyCommand command) || TryParseLoosely(clause, out command))
                commands.Add(command);
        return commands;
    }

    /// <summary>True when the phrase is about presenting a finger/hand for the pulse oximeter.</summary>
    public static bool MentionsOximeterRequest(string transcript) =>
        !string.IsNullOrWhiteSpace(transcript) && OximeterWords.IsMatch(NormalizeLetters(transcript.ToLowerInvariant()));

    public static List<string> SplitClauses(string transcript)
    {
        string text = NormalizeLetters(transcript.ToLowerInvariant());
        text = Punctuation.Replace(text, " | ");
        text = EnglishConnector.Replace(text, " | ");
        text = AndBeforeVerb.Replace(text, " | ");
        text = ArabicConnector.Replace(text, " | ");
        text = ArabicAndVerb.Replace(text, " | ");
        var clauses = new List<string>();
        // Speech-to-text often drops the commas: "raise your left hand raise your right hand".
        text = RunOnCommand.Replace(text, " | ");
        foreach (string part in text.Split('|'))
        {
            string clause = Clean(part);
            if (clause.Length > 0)
                clauses.Add(clause);
        }
        return clauses;
    }

    public static string NormalizeLetters(string text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        text = text.Replace('’', '\'').Replace('‘', '\'');
        text = ArabicDiacritics.Replace(text, string.Empty);
        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            switch (c)
            {
                case 'أ': case 'إ': case 'آ': case 'ٱ': builder.Append('ا'); break;
                case 'ى': builder.Append('ي'); break;
                case 'ة': builder.Append('ه'); break;
                case 'ؤ': builder.Append('و'); break;
                case 'ئ': builder.Append('ي'); break;
                case 'گ': builder.Append('ك'); break;
                case 'چ': builder.Append('ج'); break;
                default: builder.Append(c); break;
            }
        }
        return builder.ToString();
    }

    private static string Clean(string clause)
    {
        string text = NonWord.Replace(clause, " ");
        return Spaces.Replace(text, " ").Trim();
    }

    private static string StripPoliteness(string clause)
    {
        string text = clause;
        for (int i = 0; i < 3; i++)
        {
            string stripped = PoliteOpener.Replace(text, string.Empty, 1).Trim();
            stripped = TrailingFiller.Replace(stripped, string.Empty).Trim();
            if (stripped == text)
                break;
            text = stripped;
        }
        return text;
    }

    // ---------- free phrasing ----------
    // Questions and history-taking must never move the patient.
    private static readonly Regex NotAnInstruction = R(
        @"^(?:do|are|is|was|were|any)\b|\b(?:when|while|if|does|did|do\s+you|are\s+you|were\s+you|is\s+it|is\s+there|have\s+you|has|had|how|why|what|which|where|who|ever|usually|normally|sometimes|often|hurts?|pain\w*|ache\w*|feel\w*|trouble|difficult\w*|problems?|breath\w*|able|don't|do\s+not|never|without|about|i'll|i\s+will|i'm|i\s+am|we\s+will|yesterday|today|night|morning|before|after|because|since|family|father|mother|wife|work|job)\b|(?:^|\s)(?:متي|كيف|ليش|لماذا|هل|وين|اين|لما|اذا|يوجع\S*|الم|وجع|تحس|عندك|لا)(?:\s|$)",
        Options);
    private static readonly Regex VerbStart = R(
        @"\b(?:raise|lift|lower|drop|put|hold|bring|stretch|bend|straighten|extend|lie|lay|sleep|sit|stand|get|walk|go|come|move|step|turn|rotate|look|open|close|shut|stick|nod|shake|return|stop|relax|face)\b",
        Options);
    private static readonly Regex HandNoun = R(@"\b(?:hands?|arms?)\b|(?:^|\s)" + ArHand, Options);
    private static readonly Regex LegNoun = R(@"\b(?:legs?|knees?|foot|feet)\b|(?:^|\s)" + ArLeg, Options);
    private static readonly Regex UpWords = R(
        @"\b(?:raise\w*|rais\w*|rise|rays?|race|lift\w*|up|upwards?|higher|high|elevate)\b|(?:ارفع|رفع|شيل|فوق)", Options);
    private static readonly Regex DownWords = R(
        @"\b(?:lower\w*|down|downwards?|drop\w*|back|rest|relax\w*)\b|(?:نزل|تحت|رجع)", Options);
    private static readonly Regex LieWords = R(
        @"\b(?:lie|lay|lying|laying|lied|laid)\b.*\b(?:down|flat|back|bed|done)\b|\b(?:sleep|nap)\b|(?:^|\s)(?:نام|نامي|انسدح|تمدد)(?:\s|$)", Options);

    /// <summary>
    /// Understands an instruction that is not phrased the expected way: first by
    /// reading it again from each verb inside the sentence, then by what it mentions
    /// (a body part and a direction). Skips anything that sounds like a question.
    /// </summary>
    private static bool TryParseLoosely(string clause, out PatientBodyCommand command)
    {
        command = default;
        string c = StripPoliteness(Clean(NormalizeLetters((clause ?? string.Empty).ToLowerInvariant())));
        if (c.Length == 0 || c.Split(' ').Length > 14 || NotAnInstruction.IsMatch(c))
            return false;

        foreach (Match verb in VerbStart.Matches(c))
            if (verb.Index > 0 && TryParseClause(c.Substring(verb.Index), out command))
                return true;

        bool hand = HandNoun.IsMatch(c), leg = LegNoun.IsMatch(c);
        if ((hand || leg) && !OximeterWords.IsMatch(c))
        {
            bool down = DownWords.IsMatch(c), up = UpWords.IsMatch(c);
            if (down || up)
                return Make(hand
                        ? (down ? PatientBodyAction.LowerHand : PatientBodyAction.RaiseHand)
                        : (down ? PatientBodyAction.LowerLeg : PatientBodyAction.RaiseLeg),
                    ReadSide(c), out command);
        }
        if (LieWords.IsMatch(c)) return Make(PatientBodyAction.LieDown, PatientBodySide.Unspecified, out command);
        return false;
    }

    public static bool TryParseClause(string rawClause, out PatientBodyCommand command)
    {
        command = default;
        string c = StripPoliteness(Clean(NormalizeLetters((rawClause ?? string.Empty).ToLowerInvariant())));
        if (c.Length == 0)
            return false;

        // Order matters: specific body parts first, then posture, then walking.
        if (MatchAny(LowerLeg, c)) return Make(PatientBodyAction.LowerLeg, ReadSide(c), out command);
        if (MatchAny(RaiseLeg, c)) return Make(PatientBodyAction.RaiseLeg, ReadSide(c), out command);
        if (MatchAny(LowerHand, c)) return Make(PatientBodyAction.LowerHand, ReadSide(c), out command);
        if (MatchAny(RaiseHand, c) && !OximeterWords.IsMatch(c))
            return Make(PatientBodyAction.RaiseHand, ReadSide(c), out command);

        if (TongueOut.IsMatch(c)) return Make(PatientBodyAction.TongueOut, PatientBodySide.Unspecified, out command);
        if (OpenMouth.IsMatch(c)) return Make(PatientBodyAction.OpenMouth, PatientBodySide.Unspecified, out command);
        if (CloseMouth.IsMatch(c)) return Make(PatientBodyAction.CloseMouth, PatientBodySide.Unspecified, out command);
        if (CloseEyes.IsMatch(c)) return Make(PatientBodyAction.CloseEyes, PatientBodySide.Unspecified, out command);
        if (OpenEyes.IsMatch(c)) return Make(PatientBodyAction.OpenEyes, PatientBodySide.Unspecified, out command);
        if (ShakeHead.IsMatch(c)) return Make(PatientBodyAction.ShakeHead, PatientBodySide.Unspecified, out command);
        if (Nod.IsMatch(c)) return Make(PatientBodyAction.Nod, PatientBodySide.Unspecified, out command);

        if (LookAtPlayer.IsMatch(c))
        {
            command = new PatientBodyCommand(PatientBodyAction.Look) { Look = PatientLookDirection.AtPlayer };
            return true;
        }
        Match look = LookDirection.Match(c);
        if (look.Success)
        {
            command = new PatientBodyCommand(PatientBodyAction.Look) { Look = ReadLook(look.Groups[1].Value) };
            return true;
        }
        look = ArabicLook.Match(c);
        if (look.Success)
        {
            command = new PatientBodyCommand(PatientBodyAction.Look) { Look = ReadLook(look.Groups[1].Value) };
            return true;
        }
        if (Relax.IsMatch(c)) return Make(PatientBodyAction.Relax, PatientBodySide.Unspecified, out command);

        if (StandStill.IsMatch(c)) return Make(PatientBodyAction.Stop, PatientBodySide.Unspecified, out command);
        if (ArabicStandOrStop.IsMatch(c)) return Make(PatientBodyAction.StandOrStop, PatientBodySide.Unspecified, out command);
        if (LieDown.IsMatch(c) && !IsMatchN(c, @"\b(?:nights?|usually|comfortably|without|pillows?)\b")) return Make(PatientBodyAction.LieDown, PatientBodySide.Unspecified, out command);

        // "Step back" is relative; "come back" returns to the bed.
        if (StepBack.IsMatch(c))
        {
            command = new PatientBodyCommand(PatientBodyAction.WalkRelative)
            {
                Direction = PatientRelativeDirection.Back,
                Distance = StepLength * (c.Contains("few") ? 3 : 1)
            };
            return true;
        }
        if (ReturnToBed.IsMatch(c)) return Make(PatientBodyAction.ReturnToBed, PatientBodySide.Unspecified, out command);
        if (Stand.IsMatch(c)) return Make(PatientBodyAction.Stand, PatientBodySide.Unspecified, out command);
        if (Sit.IsMatch(c)) return Make(PatientBodyAction.Sit, PatientBodySide.Unspecified, out command);

        if (WalkAround.IsMatch(c)) return Make(PatientBodyAction.WalkAround, PatientBodySide.Unspecified, out command);
        if (OtherSidePhrase.IsMatch(c) && WalkVerb.IsMatch(c))
            return Make(PatientBodyAction.WalkToOtherSide, PatientBodySide.Unspecified, out command);
        if (GoThere.IsMatch(c)) return Make(PatientBodyAction.WalkToOtherSide, PatientBodySide.Unspecified, out command);
        if (ComeHere.IsMatch(c)) return Make(PatientBodyAction.ComeHere, PatientBodySide.Unspecified, out command);

        Match turn = Turn.Match(c);
        if (turn.Success)
            return MakeTurn(turn.Groups[1].Success ? turn.Groups[1].Value : "me", c, out command);
        turn = ArabicTurn.Match(c);
        if (turn.Success && !c.Contains("راس"))
            return MakeTurn(turn.Groups[1].Success && turn.Groups[1].Value.Length > 0 ? turn.Groups[1].Value : "ورا", c, out command);

        if (TryParseRelative(c, out command))
            return true;
        if (WalkGeneric.IsMatch(c)) return Make(PatientBodyAction.WalkToOtherSide, PatientBodySide.Unspecified, out command);

        Match named = NamedTarget.Match(c);
        if (!named.Success)
            named = ArabicNamedTarget.Match(c);
        if (named.Success)
            return MakeNamedTarget(named.Groups[1].Value, out command);

        return false;
    }

    private static bool TryParseRelative(string c, out PatientBodyCommand command)
    {
        command = default;
        Match match = TakeSteps.Match(c);
        if (match.Success)
        {
            float steps = ReadNumber(match.Groups[1].Value, 2);
            command = new PatientBodyCommand(PatientBodyAction.WalkRelative)
            {
                Direction = match.Groups[2].Success ? ReadRelative(match.Groups[2].Value) : PatientRelativeDirection.Forward,
                Distance = steps * StepLength
            };
            return true;
        }

        match = WalkRelative.Match(c);
        if (match.Success)
        {
            bool metres = Regex.IsMatch(c, @"\b(?:meters?|metres?|m)\b", Options);
            float distance = DefaultRelativeDistance;
            if (match.Groups[1].Success)
            {
                float count = ReadNumber(match.Groups[1].Value, 2);
                distance = metres ? count : count * StepLength;
            }
            command = new PatientBodyCommand(PatientBodyAction.WalkRelative)
            {
                Direction = ReadRelative(match.Groups[2].Value),
                Distance = distance
            };
            return true;
        }

        match = ArabicRelative.Match(c);
        if (match.Success)
        {
            string direction = match.Groups[2].Success ? match.Groups[2].Value : "قدام";
            float distance = DefaultRelativeDistance;
            if (match.Groups[1].Success)
                distance = ReadNumber(match.Groups[1].Value, 2) * (c.Contains("متر") ? 1f : StepLength);
            else if (c.Contains("خطوتين")) distance = 2 * StepLength;
            else if (c.Contains("خطوه")) distance = StepLength;
            command = new PatientBodyCommand(PatientBodyAction.WalkRelative)
            {
                Direction = ReadRelative(direction),
                Distance = distance
            };
            return true;
        }
        return false;
    }

    private static bool MakeTurn(string value, string clause, out PatientBodyCommand command)
    {
        value = value.ToLowerInvariant();
        if (value.Contains("me") || value == "علي" || value == "لي" || value == "ني" || clause.StartsWith("face") || clause.Contains("وجهك"))
        {
            command = new PatientBodyCommand(PatientBodyAction.FacePlayer);
            return true;
        }
        float degrees = 180f;
        if (value.Contains("left") || value.Contains("يسار") || value.Contains("شمال")) degrees = -90f;
        else if (value.Contains("right") || value.Contains("يمين")) degrees = 90f;
        command = new PatientBodyCommand(PatientBodyAction.Turn) { TurnDegrees = degrees };
        return true;
    }

    private static bool MakeNamedTarget(string target, out PatientBodyCommand command)
    {
        command = default;
        target = StripPoliteness(target).Trim();
        target = Regex.Replace(target, @"^(?:the|that|this|your)\s+", string.Empty, Options).Trim();
        target = Regex.Replace(target, @"^(?:لل|ل(?=ال))", string.Empty, Options);
        target = Regex.Replace(target, @"^ال(?=\S{2,})", string.Empty, Options).Trim();
        if (target.Length == 0)
            return false;
        if (IsMatchN(target, @"^(?:me|here|my\s+side|the\s+doctor|doctor|ني|لي|عندي|هني|هنا)$"))
            return Make(PatientBodyAction.ComeHere, PatientBodySide.Unspecified, out command);
        if (IsMatchN(target, @"^(?:(?:the\s+|your\s+)?(?:bed|place|seat|spot|start)|سرير|السرير|سريرك|مكانك|لسرير|للسرير)$"))
            return Make(PatientBodyAction.ReturnToBed, PatientBodySide.Unspecified, out command);
        if (IsMatchN(target, @"^(?:sleep|bed\b)"))
            return false;
        if (OtherSidePhrase.IsMatch(target) || IsMatchN(target, @"\b(?:wall|corner|room)\b|جدار|حيط|زاويه|ركن|غرفه"))
            return Make(PatientBodyAction.WalkToOtherSide, PatientBodySide.Unspecified, out command);
        command = new PatientBodyCommand(PatientBodyAction.WalkTo) { Target = target };
        return true;
    }

    private static bool Make(PatientBodyAction action, PatientBodySide side, out PatientBodyCommand command)
    {
        command = new PatientBodyCommand(action) { Side = side };
        return true;
    }

    private static bool MatchAny(Regex[] patterns, string text)
    {
        foreach (Regex pattern in patterns)
            if (pattern.IsMatch(text))
                return true;
        return false;
    }

    public static PatientBodySide ReadSide(string clause)
    {
        if (IsMatchN(clause, @"\b(?:both|two|all)\b|كلت|الاثنين|الثنتين|ايديك|يديك|رجولك|ريولك|رجليك"))
            return PatientBodySide.Both;
        bool left = IsMatchN(clause, @"\bleft\b|يسار|يسرى|يسري|شمال|اليسرى|اليسار");
        bool right = IsMatchN(clause, @"\bright\b|يمين|يمنى|يمني|اليمنى|اليمين");
        if (left && right) return PatientBodySide.Both;
        if (left) return PatientBodySide.Left;
        if (right) return PatientBodySide.Right;
        return PatientBodySide.Unspecified;
    }

    private static PatientLookDirection ReadLook(string word)
    {
        word = word.ToLowerInvariant();
        if (word.StartsWith("left") || word.Contains("يسار") || word.Contains("شمال")) return PatientLookDirection.Left;
        if (word.StartsWith("right") || word.Contains("يمين")) return PatientLookDirection.Right;
        if (word.StartsWith("up") || word == "ceiling" || word == "sky" || word.Contains("فوق") || word.Contains("سقف"))
            return PatientLookDirection.Up;
        if (word.StartsWith("down") || word == "floor" || word == "ground" || word.Contains("تحت") || word.Contains("ارض"))
            return PatientLookDirection.Down;
        return PatientLookDirection.Forward;
    }

    private static PatientRelativeDirection ReadRelative(string word)
    {
        word = word.ToLowerInvariant();
        if (word.StartsWith("back") || word.Contains("ورا") || word.Contains("خلف")) return PatientRelativeDirection.Back;
        if (word.Contains("left") || word.Contains("يسار") || word.Contains("شمال")) return PatientRelativeDirection.Left;
        if (word.Contains("right") || word.Contains("يمين") || word == "aside" || word == "sideways") return PatientRelativeDirection.Right;
        return PatientRelativeDirection.Forward;
    }

    private static float ReadNumber(string word, float fallback)
    {
        if (string.IsNullOrEmpty(word)) return fallback;
        if (float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
            return Math.Max(0.1f, Math.Min(value, 10f));
        return NumberWords.TryGetValue(word, out int number) ? number : fallback;
    }
}
