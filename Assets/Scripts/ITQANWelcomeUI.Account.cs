using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public partial class ITQANWelcomeUI
{
    private GameObject accountResumeRow, accountModal, accountFields, accountKeyboard;
    private TextMeshProUGUI accountButtonText, accountTitle, accountMessage, accountActionText;
    private TMP_InputField accountUsername, accountPassword, accountKeyboardTarget;
    private Button accountAction, accountClose, accountFallback;
    private bool accountUsesPassword;
    private int accountDialogVersion;
    private OSCEEvaluatorController accountEvaluator;
    private Action afterAccountSignIn;
    private string stationAccountScope;
    private int accountKeyLayer;
    private readonly List<TextMeshProUGUI> accountKeys = new List<TextMeshProUGUI>();
    private static readonly string[] AccountKeyLayers =
    {
        "1234567890qwertyuiopasdfghjklzxcvbnm@._-",
        "1234567890QWERTYUIOPASDFGHJKLZXCVBNM@._-",
        "!#$%&()*+,/:;<=>?[]^{}~\"'\\`| @._-"
    };

    private void BuildAccountWelcome(Transform page, OSCEEvaluatorController evaluator)
    {
        accountEvaluator = evaluator;
        Button button = AddButton("ITQAN Account", page, "SIGN IN", new Vector2(148f, 44f),
            new Vector2(-226f, 200f), ButtonStyle.Secondary,
            () => PromptForEvaluatorSignIn(evaluator, null, null), 14f);
        accountButtonText = button.GetComponentInChildren<TextMeshProUGUI>();
        RefreshAccountWelcome();
        StartCoroutine(evaluator.EnsureAccount(_ => RefreshAccountWelcome()));
    }

    private void RefreshAccountWelcome()
    {
        if (accountButtonText != null)
            accountButtonText.text = accountEvaluator.AccountName == null ? "SIGN IN" : "ACCOUNT";
        if (accountResumeRow != null)
            accountResumeRow.SetActive(accountEvaluator.HasSavedV3Session());
    }

    private IEnumerator AuthorizeStation(OSCEEvaluatorController evaluator)
    {
        string error = null;
        yield return evaluator.EnsureAccount(message => error = message);
        RefreshAccountWelcome();
        if (error != null || evaluator.AccountRole != "student")
        {
            PromptForEvaluatorSignIn(evaluator, () => StartCoroutine(AuthorizeStation(evaluator)),
                error ?? "Sign in with a student account to start a consultation.");
            yield break;
        }
        stationAccountScope = evaluator.AccountScope;
        StartAuthorizedStation();
    }

    internal void PromptForEvaluatorSignIn(OSCEEvaluatorController evaluator, Action resume, string message)
    {
        accountEvaluator = evaluator;
        afterAccountSignIn = resume;
        if (accountModal == null) BuildAccountModal();
        accountModal.transform.SetAsLastSibling();
        accountModal.SetActive(true);
        accountUsesPassword = false;
        RefreshSettingsTriggerVisibility();
        accountPassword.SetTextWithoutNotify(string.Empty);
        RefreshAccountModal(message);
        PlayPageIn(accountModal);
    }

    private void BuildAccountModal()
    {
        RectTransform root = AddRect("Account Dialog", generatedRoot, new Vector2(CanvasW, CanvasH), Vector2.zero);
        accountModal = root.gameObject;
        AddImage("Account Overlay", root, new Vector2(CanvasW, CanvasH), Vector2.zero,
            WithAlpha(Ink, 0.72f)).raycastTarget = true;
        AddCard("Account Card", root, new Vector2(650f, 584f), Vector2.zero, Surface);
        accountTitle = AddText("Account Title", root, "ITQAN sign-in", 30f, new Vector2(500f, 42f),
            new Vector2(0f, 246f), Ink, true);
        accountMessage = AddText("Account Status", root, string.Empty, 16f, new Vector2(540f, 72f),
            new Vector2(0f, 190f), InkSoft, false);
        accountMessage.textWrappingMode = TextWrappingModes.Normal;
        accountMessage.richText = false;
        accountFields = AddRect("Account Fields", root, new Vector2(520f, 135f), new Vector2(0f, 94f)).gameObject;
        accountUsername = AddAccountInput(accountFields.transform, "Username", 34f, false);
        accountPassword = AddAccountInput(accountFields.transform, "Password", -25f, true);
        accountUsername.onSelect.AddListener(_ => accountKeyboardTarget = accountUsername);
        accountPassword.onSelect.AddListener(_ => accountKeyboardTarget = accountPassword);
        accountKeyboardTarget = accountUsername;
        if (Application.platform == RuntimePlatform.Android) BuildAccountKeyboard(root);
        accountClose = AddButton("Cancel Account Action", root, "CLOSE", new Vector2(148f, 47f),
            new Vector2(-104f, -241f), ButtonStyle.Secondary, CloseAccountModal, 16f);
        accountAction = AddButton("Submit Account Action", root, "SIGN IN", new Vector2(185f, 47f),
            new Vector2(102f, -241f), ButtonStyle.Primary, SubmitAccountAction, 16f);
        accountActionText = accountAction.GetComponentInChildren<TextMeshProUGUI>();
        accountFallback = AddButton("Switch Account Sign-In Method", root, "USE PASSWORD", new Vector2(270f, 38f),
            new Vector2(0f, -190f), ButtonStyle.Secondary, () =>
            {
                accountUsesPassword = !accountUsesPassword;
                accountUsername.SetTextWithoutNotify(string.Empty);
                accountPassword.SetTextWithoutNotify(string.Empty);
                RefreshAccountModal(null);
            }, 14f);
    }

    private TMP_InputField AddAccountInput(Transform parent, string label, float y, bool password)
    {
        Vector2 position = new Vector2(0f, y);
        Image background = AddImage(label + " Input", parent, new Vector2(492f, 48f), position, SurfaceRaised, buttonShape);
        background.raycastTarget = true;
        var input = background.gameObject.AddComponent<TMP_InputField>();
        RectTransform viewport = AddRect("Text Area", background.transform, new Vector2(460f, 38f), Vector2.zero);
        viewport.gameObject.AddComponent<RectMask2D>();
        input.textViewport = viewport;
        input.textComponent = AddText("Value", viewport, string.Empty, 20f, new Vector2(450f, 34f),
            Vector2.zero, Ink, false, TextAlignmentOptions.Left);
        input.textComponent.richText = false;
        input.placeholder = AddText("Placeholder", viewport, label, 20f, new Vector2(450f, 34f),
            Vector2.zero, Muted, false, TextAlignmentOptions.Left);
        input.contentType = password ? TMP_InputField.ContentType.Password : TMP_InputField.ContentType.Standard;
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.characterLimit = password ? 128 : 64;
        input.shouldHideMobileInput = true;
        input.shouldHideSoftKeyboard = Application.platform == RuntimePlatform.Android;
        return input;
    }

    private void BuildAccountKeyboard(Transform parent)
    {
        accountKeyboard = AddRect("Account Keyboard", parent, new Vector2(540f, 232f),
            new Vector2(0f, -95f)).gameObject;
        for (int key = 0; key < AccountKeyLayers[0].Length; key++)
        {
            int index = key;
            Button button = AddButton("Account Key " + index, accountKeyboard.transform,
                AccountKeyLayers[0][index].ToString(), new Vector2(46f, 35f),
                new Vector2(-243f + index % 10 * 49f, 94f - index / 10 * 39f),
                ButtonStyle.Secondary, () => AppendAccountKey(index), 17f);
            accountKeys.Add(button.GetComponentInChildren<TextMeshProUGUI>());
        }
        AddButton("Keyboard Case", accountKeyboard.transform, "ABC / abc", new Vector2(133f, 34f),
            new Vector2(-164f, -64f), ButtonStyle.Secondary,
            () => SetAccountKeyLayer(accountKeyLayer == 1 ? 0 : 1), 15f);
        AddButton("Keyboard Symbols", accountKeyboard.transform, "SYMBOLS", new Vector2(133f, 34f),
            new Vector2(0f, -64f), ButtonStyle.Secondary,
            () => SetAccountKeyLayer(accountKeyLayer == 2 ? 0 : 2), 15f);
        AddButton("Keyboard Erase", accountKeyboard.transform, "DELETE", new Vector2(133f, 34f),
            new Vector2(164f, -64f), ButtonStyle.Secondary, () =>
            {
                string text = accountKeyboardTarget.text;
                if (text.Length > 0) accountKeyboardTarget.text = text.Substring(0, text.Length - 1);
            }, 15f);
    }

    private void AppendAccountKey(int index)
    {
        string layer = AccountKeyLayers[accountKeyLayer];
        if (index < layer.Length && accountKeyboardTarget.text.Length < accountKeyboardTarget.characterLimit)
            accountKeyboardTarget.text += layer[index];
    }

    private void SetAccountKeyLayer(int layer)
    {
        accountKeyLayer = layer;
        string keys = AccountKeyLayers[layer];
        for (int index = 0; index < accountKeys.Count; index++)
        {
            accountKeys[index].transform.parent.gameObject.SetActive(index < keys.Length);
            if (index < keys.Length) accountKeys[index].text = keys[index].ToString();
        }
    }

    private void RefreshAccountModal(string message)
    {
        bool signedIn = accountEvaluator.AccountName != null;
        bool remembered = accountEvaluator.AccountRemembered;
        accountTitle.text = signedIn ? "ITQAN account" : "ITQAN sign-in";
        accountMessage.text = message ?? (signedIn
            ? "Signed in as " + accountEvaluator.AccountName + " (" + accountEvaluator.AccountRole + ")." +
              (accountEvaluator.AccountLoginPersisted ? "" : " This device could not save your login.")
            : remembered ? "You can sign out to switch accounts."
            : accountUsesPassword ? "Use your existing ITQAN username and password."
            : "Enter the five-character ITQAN ID on your student dashboard.");
        accountFields.SetActive(!remembered);
        accountFallback.gameObject.SetActive(!remembered);
        accountFallback.GetComponentInChildren<TextMeshProUGUI>().text = accountUsesPassword ? "USE ITQAN ID" : "USE PASSWORD";
        accountPassword.gameObject.SetActive(accountUsesPassword);
        if (!accountUsesPassword) accountKeyboardTarget = accountUsername;
        accountUsername.characterLimit = accountUsesPassword ? 64 : 5;
        ((TextMeshProUGUI)accountUsername.placeholder).text = accountUsesPassword ? "Username" : "ITQAN ID";
        if (accountKeyboard != null) accountKeyboard.SetActive(!remembered);
        accountActionText.text = remembered ? "SIGN OUT" : "SIGN IN";
    }

    private void CloseAccountModal()
    {
        accountDialogVersion++;
        accountPassword.SetTextWithoutNotify(string.Empty);
        accountModal.SetActive(false);
        RefreshSettingsTriggerVisibility();
        afterAccountSignIn = null;
    }

    private void SubmitAccountAction()
    {
        if (!accountEvaluator.AccountBusy) StartCoroutine(SubmitAccountForm());
    }

    private IEnumerator SubmitAccountForm()
    {
        accountAction.interactable = accountClose.interactable = false;
        accountFallback.interactable = false;
        string error = null;
        if (accountEvaluator.AccountRemembered)
        {
            yield return accountEvaluator.SignOutAccount(message => error = message);
            accountUsername.SetTextWithoutNotify(string.Empty);
        }
        else
        {
            string password = accountPassword.text;
            accountPassword.SetTextWithoutNotify(string.Empty);
            if (accountUsesPassword)
                yield return accountEvaluator.SignInAccount(accountUsername.text, password, message => error = message);
            else
            {
                int dialogVersion = accountDialogVersion;
                accountClose.interactable = true;
                accountFields.SetActive(false);
                if (accountKeyboard != null) accountKeyboard.SetActive(false);
                accountFallback.gameObject.SetActive(false);
                yield return accountEvaluator.SignInHeadset(accountUsername.text, (code, automatic) =>
                    accountMessage.text = automatic
                        ? "Waiting for website approval\nOpen your student dashboard at itqanvr.com. Approve the matching headset: " + code
                        : "Approval code: " + code + "\nEnter this code on your student dashboard at itqanvr.com.",
                    () => dialogVersion != accountDialogVersion,
                    message => error = message);
            }
            if (error == null && afterAccountSignIn != null && accountEvaluator.AccountRole == "student")
            {
                Action resume = afterAccountSignIn;
                CloseAccountModal();
                resume();
            }
        }
        accountAction.interactable = accountClose.interactable = true;
        accountFallback.interactable = true;
        RefreshAccountWelcome();
        if (accountModal.activeSelf) RefreshAccountModal(error);
    }
}
