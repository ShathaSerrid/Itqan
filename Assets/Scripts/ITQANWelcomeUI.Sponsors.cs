using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Case scene only (never the tutorial): a short "thank you to our sponsors"
/// card shown when the station scene opens, before the case briefing.
/// Logos: Assets/Resources/ITQANSponsors/NAME.png (file names listed below);
/// a sponsor without a logo file is shown by name.
/// </summary>
public partial class ITQANWelcomeUI
{
    internal const string HomeScene = "Assets/Scenes/ITQAN_Home.unity";

    private static readonly (string name, string logo)[] Sponsors =
    {
        ("Alsayer", "Alsayer"),
        ("Al Ahleia Insurance Company", "AlAhleia"),
        ("Gulf Cables & Electrical Industries Group", "GulfCable"),
        ("Easa Husain Al-Yousifi & Sons Co.", "AlYousifi"),
    };

    [Header("Sponsors")]
    [Tooltip("Show the sponsor thanks card before the case briefing (case scene only).")]
    [SerializeField] private bool showSponsorThanks = true;
    [Min(3f)]
    [SerializeField] private float sponsorThanksSeconds = 10f;

    private GameObject sponsorPage;
    private bool enteredFromHome;

    /// <summary>
    /// Station look and controls (dock position, examination menu, subtitles).
    /// The tutorial uses the same layout as the real case so practice matches
    /// it; scoring and evaluation stay case-only (UsesV3Station).
    /// </summary>
    private bool UsesV3Layout => UsesV3Station || (Application.isPlaying && practiceTutorial);

    /// <summary>Called by the home menu: the next case scene opens straight on the briefing.</summary>
    internal static void RequestBriefingOnNextLoad() => openBriefingOnNextLoad = true;

    private void ShowSponsorThanksThen(Action next)
    {
        if (!showSponsorThanks || practiceTutorial)
        {
            next();
            return;
        }

        welcomePage.SetActive(false);
        if (settingsButtonObject != null) settingsButtonObject.SetActive(false);

        RectTransform page = AddRect("Sponsor Thanks", generatedRoot, new Vector2(CanvasW, CanvasH), Vector2.zero);
        sponsorPage = page.gameObject;
        AddCard("Sponsor Card", page, new Vector2(780f, 520f), Vector2.zero, WithAlpha(Surface, panelOpacity));
        AddText("Sponsor Kicker", page, "WITH GRATITUDE", 15f, new Vector2(600f, 24f), new Vector2(0f, 220f), Accent, true)
            .characterSpacing = 6f;
        AddText("Sponsor Title", page, "Thank you to our sponsors", 36f, new Vector2(680f, 50f),
            new Vector2(0f, 180f), Ink, true);
        TextMeshProUGUI lead = AddText("Sponsor Lead", page,
            "ITQAN was made possible with the support of these organisations.", 18f,
            new Vector2(620f, 30f), new Vector2(0f, 138f), InkSoft);
        lead.textWrappingMode = TextWrappingModes.Normal;

        for (int i = 0; i < Sponsors.Length; i++)
        {
            int column = i % 2, row = i / 2;
            Vector2 position = new Vector2(column == 0 ? -178f : 178f, 26f - row * 128f);
            AddImage("Sponsor Tile Border", page, new Vector2(344f, 122f), position, Line, smallShape);
            Image tile = AddImage("Sponsor Tile", page, new Vector2(340f, 118f), position, Color.white, smallShape);
            Sprite logo = LoadSponsorLogo(Sponsors[i].logo);
            if (logo != null)
            {
                Image image = AddImage("Sponsor Logo", tile.transform, new Vector2(316f, 98f), Vector2.zero, Color.white);
                image.sprite = logo;
                image.type = Image.Type.Simple;
                image.preserveAspect = true;
            }
            else
            {
                TextMeshProUGUI name = AddText("Sponsor Name", tile.transform, Sponsors[i].name, 19f,
                    new Vector2(300f, 90f), Vector2.zero, Ink, true);
                name.textWrappingMode = TextWrappingModes.Normal;
                name.enableAutoSizing = true;
                name.fontSizeMin = 13f;
                name.fontSizeMax = 19f;
            }
        }

        bool done = false;
        void Continue()
        {
            if (done) return;
            done = true;
            if (sponsorPage != null) Destroy(sponsorPage);
            sponsorPage = null;
            next();
        }

        AddButton("Sponsor Continue", page, "CONTINUE", new Vector2(240f, 56f), new Vector2(0f, -212f),
            ButtonStyle.Primary, Continue, 19f);
        PlayPageIn(sponsorPage);
        StartCoroutine(SponsorAutoContinue(Continue));
    }

    private IEnumerator SponsorAutoContinue(Action continueAction)
    {
        yield return new WaitForSecondsRealtime(sponsorThanksSeconds);
        continueAction();
    }

    // Logos are plain PNGs in Resources/ITQANSponsors (any import type works).
    private static Sprite LoadSponsorLogo(string file)
    {
        Sprite sprite = Resources.Load<Sprite>("ITQANSponsors/" + file);
        if (sprite != null) return sprite;
        Texture2D texture = Resources.Load<Texture2D>("ITQANSponsors/" + file);
        if (texture == null) return null;
        return Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
    }

    private void ReturnHome()
    {
        // After a case, go straight to the case list; after the tutorial, to the home page.
        if (!practiceTutorial) ITQANHomeMenu.OpenCasesOnNextLoad();
        if (Application.CanStreamedLevelBeLoaded(HomeScene)) LoadPracticeDestination(HomeScene);
        else Debug.LogError("ITQAN home scene is missing from the build scene list: " + HomeScene, this);
    }
}
