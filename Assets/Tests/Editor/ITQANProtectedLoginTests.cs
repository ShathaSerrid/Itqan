#if UNITY_EDITOR_WIN
using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public sealed class ITQANProtectedLoginTests
{
    [Test]
    public void WindowsVaultProtectsAndReplacesLoginAndRejectsAnotherOrigin()
    {
        Type vault = typeof(ITQANWelcomeUI).Assembly.GetType("ITQANProtectedLogin", true);
        object Call(string method, params object[] args) =>
            vault.GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args);
        string origin = "https://" + Guid.NewGuid().ToString("N") + ".invalid";
        string other = "https://" + Guid.NewGuid().ToString("N") + ".invalid";
        string folder = Path.Combine(Application.persistentDataPath, "ITQANAccounts");
        string FileFor(string url) => Path.Combine(folder, Call("Fingerprint", url) + ".bin");
        string first = Guid.NewGuid().ToString("N");
        string second = Guid.NewGuid().ToString("N");
        try
        {
            Assert.That(Call("Save", origin, first), Is.EqualTo(true));
            Assert.That(Call("Read", origin), Is.EqualTo(first));
            Assert.That(System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(FileFor(origin))),
                Does.Not.Contain(first));
            File.Copy(FileFor(origin), FileFor(other));
            Assert.That(Call("Read", other), Is.Null);
            Assert.That(Call("Save", origin, second), Is.EqualTo(true));
            Assert.That(Call("Read", origin), Is.EqualTo(second));
            Assert.That(Call("Clear", origin), Is.EqualTo(true));
            Assert.That(Call("Read", origin), Is.Null);
        }
        finally
        {
            Call("Clear", origin);
            Call("Clear", other);
        }
    }
}
#endif
