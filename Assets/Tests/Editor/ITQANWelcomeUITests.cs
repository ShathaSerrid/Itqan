using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class ITQANWelcomeUITests
{
    private const BindingFlags PrivateInstance =
        BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void RuntimeText_OnInactivePage_HasValidFontAndMaterial()
    {
        GameObject host = CreateUiHost();
        try
        {
            ITQANWelcomeUI ui = host.GetComponent<ITQANWelcomeUI>();
            GameObject inactivePage = new GameObject("Inactive Page", typeof(RectTransform));
            inactivePage.transform.SetParent(host.transform, false);
            inactivePage.SetActive(false);

            // Reflection does not supply optional parameters, so the alignment
            // argument added by the redesign is passed explicitly.
            TextMeshProUGUI text = (TextMeshProUGUI)Invoke(
                ui, "AddText",
                "Runtime Test Text", inactivePage.transform, "Feedback item", 19f,
                new Vector2(720f, 40f), Vector2.zero, Color.black, false,
                TextAlignmentOptions.Center);

            Assert.That(text.font, Is.Not.Null);
            Assert.That(text.fontSharedMaterial, Is.Not.Null);
            Assert.DoesNotThrow(() => text.GetPreferredValues(text.text, 720f, 0f));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void OfflineFeedbackResult_IsDeferredThenRenderedByShowFeedbackButton()
    {
        GameObject host = CreateUiHost();
        try
        {
            ITQANWelcomeUI ui = host.GetComponent<ITQANWelcomeUI>();
            GameObject completion = CreatePage("Station Completion Page", host.transform);
            GameObject feedback = CreatePage("Performance Feedback Page", host.transform);
            SetField(ui, "completionPage", completion);
            SetField(ui, "feedbackPage", feedback);

            Invoke(ui, "BuildCompletionPage", completion.transform);
            Invoke(ui, "BuildFeedbackPage", feedback.transform);

            completion.SetActive(true);
            feedback.SetActive(false);
            SetField(ui, "stationCompleted", true);

            var result = new OSCEFeedbackData
            {
                assessmentStatus = "VALIDATED",
                hasValidatedFinalScore = true,
                totalScore = 85f,
                passFail = "PASS",
                editorOnlyTestData = true
            };
            result.categoryScores.Add(new OSCEFeedbackCategoryScore
            {
                label = "Communication",
                earnedPoints = 15f,
                maxPoints = 30f
            });
            result.whatYouDidWell.Add("[EDITOR TEST] Strength rendered.");
            result.whatNeedsImprovement.Add("[EDITOR TEST] Improvement rendered.");
            result.recommendations.Add("[EDITOR TEST] Recommendation rendered.");

            Assert.DoesNotThrow(() => ui.ReceiveEvaluationResults(result));

            // The redesigned page builds its score overview on demand; while the
            // page is inactive the result must only be stored.
            RectTransform overview = GetField<RectTransform>(ui, "overviewRoot");
            Assert.That(overview.childCount, Is.EqualTo(0),
                "Inactive feedback should store results without constructing TMP layout objects.");

            // The completion page reflects the stored result before it is opened.
            Assert.That(GetField<TextMeshProUGUI>(ui, "evalTitle").text,
                Is.EqualTo("Provisional feedback ready"));

            Button showFeedback = completion.GetComponentsInChildren<Button>(true)
                .Single(button => button.gameObject.name == "Evaluation Primary Button");
            Assert.That(showFeedback.gameObject.activeInHierarchy, Is.True);
            Assert.That(showFeedback.interactable, Is.True);
            Assert.That(showFeedback.GetComponentInChildren<TextMeshProUGUI>().text,
                Is.EqualTo("VIEW FEEDBACK"));

            Assert.DoesNotThrow(() => showFeedback.onClick.Invoke());
            Assert.That(completion.activeSelf, Is.False);
            Assert.That(feedback.activeSelf, Is.True);
            Assert.That(overview.childCount, Is.GreaterThan(0),
                "VIEW FEEDBACK should render the stored result.");

            // Editor-only/draft diagnostic totals must never render as an official grade.
            string[] overviewText = overview.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Select(label => label.text)
                .ToArray();
            Assert.That(FindText(overview, "Score Value").text, Is.EqualTo("—"));
            Assert.That(overviewText, Has.None.EqualTo("PASS"));
            Assert.That(overviewText, Has.None.EqualTo("Communication"));
            Assert.That(result.hasValidatedFinalScore, Is.False);
            Assert.That(result.passFail, Is.Null);
            Assert.That(result.categoryScores, Is.Empty);
            Assert.That(GetField<TextMeshProUGUI>(ui, "feedbackEditorTestBanner").text,
                Does.Contain("EDITOR-ONLY TEST DATA"));

            // Every evaluator item is presented on its own card, in order, through
            // the Next control: strengths, then key mistakes, then recommendations.
            Button next = feedback.GetComponentsInChildren<Button>(true)
                .Single(button => button.gameObject.name == "Next Card Button");
            TextMeshProUGUI eyebrow = GetField<TextMeshProUGUI>(ui, "cardEyebrow");
            TextMeshProUGUI body = GetField<TextMeshProUGUI>(ui, "cardBody");

            overview.GetComponentsInChildren<Button>(true)
                .Single(button => button.gameObject.name == "Strengths Section").onClick.Invoke();
            Assert.That(eyebrow.text, Is.EqualTo("DONE WELL 1 OF 1"));
            Assert.That(body.text, Does.Contain("Strength rendered"));

            next.onClick.Invoke();
            Assert.That(eyebrow.text, Is.EqualTo("TO IMPROVE 1 OF 1"));
            Assert.That(body.text, Does.Contain("Improvement rendered"));

            next.onClick.Invoke();
            Assert.That(eyebrow.text, Is.EqualTo("TIP 1 OF 1"));
            Assert.That(body.text, Does.Contain("Recommendation rendered"));

            // Finishing the last section returns to the overview.
            next.onClick.Invoke();
            Assert.That(overview.gameObject.activeSelf, Is.True);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void StartingANewStationClearsFeedbackFromThePreviousSession()
    {
        GameObject host = CreateUiHost();
        try
        {
            ITQANWelcomeUI ui = host.GetComponent<ITQANWelcomeUI>();
            var previous = new OSCEFeedbackData
            {
                assessmentStatus = "DRAFT_REVIEW_ONLY",
                statusMessage = "DRAFT RUBRIC — EVIDENCE REVIEW ONLY; NO FINAL GRADE"
            };
            previous.whatYouDidWell.Add("Previous-session feedback.");
            ui.ReceiveEvaluationResults(previous);
            Assert.That(GetField<OSCEFeedbackData>(ui, "feedbackData"), Is.SameAs(previous));

            Invoke(ui, "StartStationTimer");

            Assert.That(GetField<OSCEFeedbackData>(ui, "feedbackData"), Is.Null);
            Assert.That(GetField<object>(ui, "feedbackState").ToString(),
                Is.EqualTo("Unavailable"));
            ui.StopAllCoroutines();
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void ApprovedCompleteFeedbackRendersOfficialScoreVerdictAndFiveCategories()
    {
        GameObject host = CreateUiHost();
        try
        {
            ITQANWelcomeUI ui = host.GetComponent<ITQANWelcomeUI>();
            GameObject completion = CreatePage("Station Completion Page", host.transform);
            GameObject feedback = CreatePage("Performance Feedback Page", host.transform);
            SetField(ui, "completionPage", completion);
            SetField(ui, "feedbackPage", feedback);
            Invoke(ui, "BuildCompletionPage", completion.transform);
            Invoke(ui, "BuildFeedbackPage", feedback.transform);

            completion.SetActive(true);
            feedback.SetActive(false);
            SetField(ui, "stationCompleted", true);

            var result = new OSCEFeedbackData
            {
                assessmentStatus = "VALIDATED",
                hasValidatedFinalScore = true,
                totalScore = 60f,
                passFail = "PASS",
                editorOnlyTestData = false
            };
            string[] labels =
            {
                "History taking", "Physical examination", "Diagnosis and reasoning",
                "Red flags and safety", "Communication"
            };
            float[] earned = { 25f, 0f, 15f, 15f, 5f };
            float[] maximum = { 25f, 15f, 15f, 15f, 30f };
            for (int i = 0; i < labels.Length; i++)
                result.categoryScores.Add(new OSCEFeedbackCategoryScore
                {
                    label = labels[i],
                    earnedPoints = earned[i],
                    maxPoints = maximum[i]
                });
            result.whatYouDidWell.Add("Validated strength.");

            ui.ReceiveEvaluationResults(result);
            OpenFeedback(completion);

            RectTransform overview = GetField<RectTransform>(ui, "overviewRoot");
            string[] text = overview.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Select(label => label.text)
                .ToArray();
            Assert.That(FindText(overview, "Score Value").text, Is.EqualTo("60"));
            Assert.That(FindText(overview, "Score Max").text, Is.EqualTo("/ 100"));
            Assert.That(text, Has.Some.EqualTo("PASS"));
            foreach (string label in labels)
                Assert.That(text, Has.Some.EqualTo(label));
            Assert.That(GetField<TextMeshProUGUI>(ui, "evalTitle").text,
                Is.EqualTo("Feedback ready"));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void IncompleteAssessment_ShowsShortBannerFullNoticeAndNoScore()
    {
        GameObject host = CreateUiHost();
        try
        {
            ITQANWelcomeUI ui = host.GetComponent<ITQANWelcomeUI>();
            GameObject completion;
            GameObject feedback = BuildFeedbackPages(ui, host, out completion);

            const string limitation =
                "ASSESSMENT INCOMPLETE — 9 required item(s) were UNASSESSABLE because source data or " +
                "functionality was unavailable. Missing data has not been treated as student failure; " +
                "no official total or PASS/FAIL was issued.";
            var result = new OSCEFeedbackData
            {
                assessmentStatus = "INCOMPLETE",
                statusMessage = limitation,
                hasValidatedFinalScore = false
            };
            result.technicalLimitations.Add(limitation);
            result.whatYouDidWell.Add("[STRENGTH • STRENGTH] Onset: Asked when the pain started.");

            ui.ReceiveEvaluationResults(result);
            Assert.That(GetField<TextMeshProUGUI>(ui, "evalTitle").text,
                Is.EqualTo("Provisional feedback ready"));
            OpenFeedback(completion);

            TextMeshProUGUI banner = GetField<TextMeshProUGUI>(ui, "feedbackEditorTestBanner");
            Assert.That(banner.text, Is.EqualTo("ASSESSMENT INCOMPLETE — NO OFFICIAL GRADE"));
            banner.ForceMeshUpdate();
            Assert.That(banner.isTextTruncated, Is.False);
            Assert.That(banner.preferredWidth, Is.LessThanOrEqualTo(banner.rectTransform.rect.width));

            RectTransform overview = GetField<RectTransform>(ui, "overviewRoot");
            TextMeshProUGUI notice = FindText(overview, "Assessment Notice");
            Assert.That(notice.text, Does.StartWith("<b>Why there is no official grade:</b>").IgnoreCase);
            Assert.That(notice.text, Does.EndWith(limitation.Replace(
                "treated as student failure", "counted against you")));
            Assert.That(notice.textWrappingMode, Is.EqualTo(TextWrappingModes.Normal));
            notice.ForceMeshUpdate();
            Assert.That(notice.isTextTruncated, Is.False, "The full explanation must fit its notice area.");

            string[] text = overview.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Select(label => label.text).ToArray();
            Assert.That(FindText(overview, "Score Value").text, Is.EqualTo("—"));
            Assert.That(text, Has.None.EqualTo("PASS"));
            Assert.That(text, Has.None.EqualTo("FAIL"));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void StructuredFeedbackCards_SeparateFindingTypeAndPageLongEvidence()
    {
        GameObject host = CreateUiHost();
        try
        {
            ITQANWelcomeUI ui = host.GetComponent<ITQANWelcomeUI>();
            GameObject completion;
            GameObject feedback = BuildFeedbackPages(ui, host, out completion);

            string longBehavior = string.Concat(Enumerable.Repeat(
                "The student did not ask about smoking, family history or cholesterol. ", 12));
            var strength = new OSCEStructuredFeedbackItem
            {
                title = "Pain characterisation", rating = "met",
                feedbackClassification = "demonstrated_strength", priority = "strength",
                observedBehavior = "Explored onset, character and radiation.",
                evidenceQuote = "Does the pain spread anywhere?"
            };
            var mistake = new OSCEStructuredFeedbackItem
            {
                title = "Cardiac risk factors", rating = "not_met",
                feedbackClassification = "omitted_requirement", priority = "high",
                isOmittedRequirement = true, observedBehavior = longBehavior,
                evidenceQuote = "Okay, thank you.",
                recommendation = "Ask systematically about cardiovascular risk factors.",
                suggestedWording = "Do you smoke, or does heart disease run in your family?"
            };
            var result = new OSCEFeedbackData { assessmentStatus = "INCOMPLETE" };
            result.leadingStrengths.Add(strength);
            result.priorityImprovements.Add(mistake);
            result.whatYouDidWell.Add("[STRENGTH • STRENGTH] Pain characterisation: legacy text");
            result.whatNeedsImprovement.Add("[OMITTED REQUIREMENT • HIGH] Cardiac risk factors: legacy text");
            result.recommendations.Add("Cardiac risk factors: legacy recommendation");

            ui.ReceiveEvaluationResults(result);
            OpenFeedback(completion);

            Button next = feedback.GetComponentsInChildren<Button>(true)
                .Single(button => button.gameObject.name == "Next Card Button");
            TextMeshProUGUI eyebrow = GetField<TextMeshProUGUI>(ui, "cardEyebrow");
            TextMeshProUGUI type = GetField<TextMeshProUGUI>(ui, "cardTypeLabel");
            TextMeshProUGUI title = GetField<TextMeshProUGUI>(ui, "cardTitle");
            TextMeshProUGUI body = GetField<TextMeshProUGUI>(ui, "cardBody");
            TextMeshProUGUI nextLabel = GetField<TextMeshProUGUI>(ui, "nextLabel");

            next.onClick.Invoke();
            Assert.That(eyebrow.text, Is.EqualTo("DONE WELL 1 OF 1"));
            Assert.That(type.text, Is.EqualTo("WHAT YOU DID WELL"));
            Assert.That(title.text, Is.EqualTo("Pain characterisation"));
            Assert.That(body.text, Does.Contain("Does the pain spread anywhere?"));

            next.onClick.Invoke();
            Assert.That(eyebrow.text, Is.EqualTo("TO IMPROVE 1 OF 1"));
            Assert.That(type.text, Is.EqualTo("MISSED  /  HIGH PRIORITY"));
            Assert.That(title.text, Is.EqualTo("Cardiac risk factors"));
            Assert.That(title.text, Does.Not.Contain("["));
            Assert.That(body.text, Does.Contain("EVIDENCE").And.Contain("Okay, thank you."));
            Assert.That(body.overflowMode, Is.EqualTo(TextOverflowModes.Page));

            // The long finding is split into pages instead of being truncated.
            int pages = GetField<int>(ui, "currentCardPageCount");
            Assert.That(pages, Is.GreaterThan(1));
            Assert.That(nextLabel.text, Is.EqualTo("MORE"));
            for (int page = 2; page <= pages; page++)
            {
                next.onClick.Invoke();
                Assert.That(eyebrow.text, Is.EqualTo("TO IMPROVE 1 OF 1"));
                Assert.That(body.pageToDisplay, Is.EqualTo(page));
            }
            Assert.That(nextLabel.text, Is.EqualTo("NEXT SECTION"));

            next.onClick.Invoke();
            Assert.That(eyebrow.text, Is.EqualTo("TIP 1 OF 1"));
            Assert.That(title.text, Is.EqualTo("Cardiac risk factors"));
            Assert.That(body.text, Does.Contain("Ask systematically")
                .And.Contain("Do you smoke, or does heart disease run in your family?"));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void ExaminationMenu_LabelsOnlyInstrumentedExamsAvailableAndShowsInstructions()
    {
        GameObject host = CreateUiHost();
        try
        {
            ITQANWelcomeUI ui = host.GetComponent<ITQANWelcomeUI>();
            SetField(ui, "vitalSignsAvailable", true);
            SetField(ui, "cardiovascularExaminationAvailable", true);
            SetField(ui, "respiratoryExaminationAvailable", true);
            GameObject menu = CreatePage("Examination Menu", host.transform);
            Invoke(ui, "BuildExaminationMenu", menu.transform);

            Assert.That(StatusOf(menu, "Pulse oximetry"), Is.EqualTo("AVAILABLE"));
            Assert.That(StatusOf(menu, "Lung auscultation"), Is.EqualTo("AVAILABLE"));
            Assert.That(StatusOf(menu, "Heart auscultation"), Is.EqualTo("AVAILABLE"));
            Assert.That(StatusOf(menu, "Blood pressure"), Is.EqualTo("NOT AVAILABLE"));
            Assert.That(StatusOf(menu, "Temperature"), Is.EqualTo("NOT AVAILABLE"));
            Assert.That(StatusOf(menu, "12-lead ECG"), Is.EqualTo("NOT AVAILABLE"));

            TextMeshProUGUI instruction = GetField<TextMeshProUGUI>(ui, "examinationInstruction");
            Assert.That(instruction.text, Is.EqualTo("Choose an examination"));

            ClickOption(menu, "Pulse oximetry");
            Assert.That(instruction.text, Does.Contain("finger").And.Contain("oximeter"));

            ClickOption(menu, "Heart auscultation");
            Assert.That(instruction.text, Does.Contain("aortic").And.Contain("mitral"));

            ClickOption(menu, "Blood pressure");
            Assert.That(instruction.text, Does.StartWith("Not available"));

            ClickOption(menu, "Temperature");
            Assert.That(instruction.text, Does.StartWith("Not available"));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void ExaminationMenu_LabelsContextualTemperatureAndEcgAsPracticeOnly()
    {
        GameObject host = CreateUiHost();
        try
        {
            ITQANWelcomeUI ui = host.GetComponent<ITQANWelcomeUI>();
            SetField(ui, "temperatureAvailable", true);
            SetField(ui, "ecgAvailable", true);
            GameObject menu = CreatePage("Examination Menu", host.transform);
            Invoke(ui, "BuildExaminationMenu", menu.transform);

            Assert.That(StatusOf(menu, "Temperature"),
                Is.EqualTo("PRACTICE ONLY - NOT ASSESSED"));
            Assert.That(StatusOf(menu, "12-lead ECG"),
                Is.EqualTo("PRACTICE ONLY - NOT ASSESSED"));

            TextMeshProUGUI instruction = GetField<TextMeshProUGUI>(
                ui, "examinationInstruction");
            ClickOption(menu, "Temperature");
            Assert.That(instruction.text, Does.Contain("not scored"));
            ClickOption(menu, "12-lead ECG");
            Assert.That(instruction.text, Does.Contain("not scored"));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void BedsideControls_StayLeftWithReturnButtonBelowInstructions()
    {
        GameObject host = CreateUiHost();
        try
        {
            ITQANWelcomeUI ui = host.GetComponent<ITQANWelcomeUI>();
            GameObject page = CreatePage("Consultation HUD", host.transform);
            Invoke(ui, "BuildConsultationHud", page.transform);

            GameObject controls = GetField<GameObject>(ui, "bedsideControls");
            RectTransform instructions = controls.transform
                .Find("Examination Instructions").GetComponent<RectTransform>();
            RectTransform back = controls.transform
                .Find("Leave Bedside Button").GetComponent<RectTransform>();

            Assert.That(instructions.anchoredPosition.x, Is.LessThan(-100f));
            Assert.That(back.anchoredPosition.x, Is.EqualTo(instructions.anchoredPosition.x));
            Assert.That(back.anchoredPosition.y,
                Is.LessThan(instructions.anchoredPosition.y - 40f));
            Assert.That(GetField<float>(ui, "bedsideUiDistance"),
                Is.InRange(0.5f, 0.7f));
            Assert.That(GetField<float>(ui, "bedsidePatientDistance"),
                Is.GreaterThanOrEqualTo(1f));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void IncompleteResultCarryingAScore_NeverRendersOfficialGrade()
    {
        GameObject host = CreateUiHost();
        try
        {
            ITQANWelcomeUI ui = host.GetComponent<ITQANWelcomeUI>();
            GameObject completion;
            BuildFeedbackPages(ui, host, out completion);

            var result = new OSCEFeedbackData
            {
                assessmentStatus = "INCOMPLETE",
                hasValidatedFinalScore = true,
                totalScore = 72f,
                passFail = "PASS"
            };
            result.categoryScores.Add(new OSCEFeedbackCategoryScore
                { label = "Communication", earnedPoints = 20f, maxPoints = 30f });
            result.whatYouDidWell.Add("Validated strength.");

            ui.ReceiveEvaluationResults(result);
            OpenFeedback(completion);

            RectTransform overview = GetField<RectTransform>(ui, "overviewRoot");
            string[] text = overview
                .GetComponentsInChildren<TextMeshProUGUI>(true).Select(label => label.text).ToArray();
            Assert.That(FindText(overview, "Score Value").text, Is.EqualTo("—"));
            Assert.That(text, Has.None.EqualTo("PASS"));
            Assert.That(result.hasValidatedFinalScore, Is.False);
            Assert.That(GetField<TextMeshProUGUI>(ui, "feedbackEditorTestBanner").text,
                Is.EqualTo("ASSESSMENT INCOMPLETE — NO OFFICIAL GRADE"));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void LongReviewOnlyStatus_UsesShortBannerAndFullNotice()
    {
        GameObject host = CreateUiHost();
        try
        {
            ITQANWelcomeUI ui = host.GetComponent<ITQANWelcomeUI>();
            GameObject completion;
            BuildFeedbackPages(ui, host, out completion);

            const string status = "GRADING NOT AUTHORIZED — EVIDENCE REVIEW ONLY; NO FINAL GRADE";
            var result = new OSCEFeedbackData
            {
                assessmentStatus = "DRAFT_REVIEW_ONLY",
                statusMessage = status
            };
            result.whatYouDidWell.Add("Validated strength.");

            ui.ReceiveEvaluationResults(result);
            OpenFeedback(completion);

            TextMeshProUGUI banner = GetField<TextMeshProUGUI>(ui, "feedbackEditorTestBanner");
            Assert.That(banner.text, Is.EqualTo("EVIDENCE REVIEW ONLY — NO OFFICIAL GRADE"));
            banner.ForceMeshUpdate();
            Assert.That(banner.isTextTruncated, Is.False);

            TextMeshProUGUI notice = FindText(GetField<RectTransform>(ui, "overviewRoot"), "Assessment Notice");
            Assert.That(notice.text, Is.EqualTo(status));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void FeedbackCards_LabelEvidenceSourceAndPageLongQuotesAndRecommendations()
    {
        GameObject host = CreateUiHost();
        try
        {
            ITQANWelcomeUI ui = host.GetComponent<ITQANWelcomeUI>();
            GameObject completion;
            GameObject feedback = BuildFeedbackPages(ui, host, out completion);

            string longQuote = string.Concat(Enumerable.Repeat(
                "I just need to get through these questions quickly, ", 7)).Trim();
            string longRecommendation = string.Concat(Enumerable.Repeat(
                "Acknowledge the patient's concern before moving on and check understanding. ", 10));
            var misconduct = new OSCEStructuredFeedbackItem
            {
                title = "Respectful, patient-centred communication", rating = "not_met",
                feedbackClassification = "observed_misconduct", priority = "critical",
                isObservedMisconduct = true, observedBehavior = "Dismissed the patient's worry.",
                evidenceSource = "transcript", evidenceQuote = longQuote,
                recommendation = longRecommendation
            };
            var result = new OSCEFeedbackData { assessmentStatus = "INCOMPLETE" };
            result.priorityImprovements.Add(misconduct);
            result.whatNeedsImprovement.Add("legacy");
            result.recommendations.Add("legacy");

            ui.ReceiveEvaluationResults(result);
            OpenFeedback(completion);

            Button next = feedback.GetComponentsInChildren<Button>(true)
                .Single(button => button.gameObject.name == "Next Card Button");
            TextMeshProUGUI type = GetField<TextMeshProUGUI>(ui, "cardTypeLabel");
            TextMeshProUGUI title = GetField<TextMeshProUGUI>(ui, "cardTitle");
            TextMeshProUGUI body = GetField<TextMeshProUGUI>(ui, "cardBody");

            next.onClick.Invoke(); // Strengths (empty)
            next.onClick.Invoke(); // Key mistake
            Assert.That(type.text, Is.EqualTo("COMMUNICATION CONCERN  /  CRITICAL PRIORITY"));
            title.ForceMeshUpdate();
            Assert.That(title.isTextTruncated, Is.False);
            Assert.That(body.text, Does.Contain("FROM THE CONSULTATION TRANSCRIPT").And.Contain(longQuote));

            // Step through every page of the key mistake, then reach the recommendation.
            while (GetField<TextMeshProUGUI>(ui, "nextLabel").text == "MORE")
                next.onClick.Invoke();
            next.onClick.Invoke();
            Assert.That(GetField<TextMeshProUGUI>(ui, "cardEyebrow").text,
                Is.EqualTo("TIP 1 OF 1"));
            Assert.That(body.text, Does.Contain(longRecommendation.Trim()));
            Assert.That(GetField<int>(ui, "currentCardPageCount"), Is.GreaterThan(1),
                "A long recommendation is paged rather than cut off.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void TechnicalLimitationFinding_IsLabelledNotScored()
    {
        var item = new OSCEStructuredFeedbackItem
            { rating = "not_met", isTechnicalLimitation = true };
        Assert.That(ITQANWording.FindingKind(item),
            Is.EqualTo("TECHNICAL ISSUE — NOT COUNTED AGAINST YOU"));
    }

    private static GameObject BuildFeedbackPages(ITQANWelcomeUI ui, GameObject host, out GameObject completion)
    {
        completion = CreatePage("Station Completion Page", host.transform);
        GameObject feedback = CreatePage("Performance Feedback Page", host.transform);
        SetField(ui, "completionPage", completion);
        SetField(ui, "feedbackPage", feedback);
        Invoke(ui, "BuildCompletionPage", completion.transform);
        Invoke(ui, "BuildFeedbackPage", feedback.transform);
        completion.SetActive(true);
        feedback.SetActive(false);
        SetField(ui, "stationCompleted", true);
        return feedback;
    }

    private static void OpenFeedback(GameObject completion)
    {
        completion.GetComponentsInChildren<Button>(true)
            .Single(button => button.gameObject.name == "Evaluation Primary Button")
            .onClick.Invoke();
    }

    private static TextMeshProUGUI FindText(Transform root, string name)
    {
        return root.GetComponentsInChildren<TextMeshProUGUI>(true)
            .Single(label => label.gameObject.name == name);
    }

    private static string StatusOf(GameObject menu, string option)
    {
        return menu.GetComponentsInChildren<TextMeshProUGUI>(true)
            .Single(label => label.gameObject.name == option + " Availability").text;
    }

    private static void ClickOption(GameObject menu, string option)
    {
        menu.GetComponentsInChildren<Button>(true)
            .Single(button => button.gameObject.name == option + " Button")
            .onClick.Invoke();
    }

    private static GameObject CreateUiHost()
    {
        return new GameObject(
            "ITQAN UI Test Host",
            typeof(RectTransform), typeof(Canvas), typeof(ITQANWelcomeUI));
    }

    private static GameObject CreatePage(string name, Transform parent)
    {
        GameObject page = new GameObject(name, typeof(RectTransform));
        page.transform.SetParent(parent, false);
        return page;
    }

    private static object Invoke(object target, string methodName, params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(methodName, PrivateInstance);
        Assert.That(method, Is.Not.Null, "Missing method: " + methodName);
        try
        {
            return method.Invoke(target, args);
        }
        catch (TargetInvocationException exception) when (exception.InnerException != null)
        {
            throw exception.InnerException;
        }
    }

    private static void SetField(object target, string fieldName, object value)
    {
        FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
        Assert.That(field, Is.Not.Null, "Missing field: " + fieldName);
        field.SetValue(target, value);
    }

    private static T GetField<T>(object target, string fieldName)
    {
        FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
        Assert.That(field, Is.Not.Null, "Missing field: " + fieldName);
        return (T)field.GetValue(target);
    }
}
