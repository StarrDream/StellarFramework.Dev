using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using StellarFramework.Bindable;
using StellarFramework.Event;

namespace StellarFramework.Tests.FrameworkValidation
{
    public sealed class BindableReadOnlyContractTests
    {
        [Test]
        public void ReadOnlyBindableListExposesReadAndSubscribeWithoutMutators()
        {
            var list = new BindableList<string>();
            IReadOnlyBindableList<string> readOnly = list;

            var received = new List<ListEvent<string>>();
            IUnRegister handle = readOnly.Register(e => received.Add(e));

            list.Add("alpha");
            list.Add("beta");
            list[0] = "ALPHA";
            list.Remove("beta");

            Assert.That(readOnly.Count, Is.EqualTo(1));
            Assert.That(readOnly[0], Is.EqualTo("ALPHA"));
            Assert.That(readOnly.Contains("ALPHA"), Is.True);
            Assert.That(readOnly.IndexOf("ALPHA"), Is.EqualTo(0));
            Assert.That(readOnly.ToArray(), Is.EqualTo(new[] { "ALPHA" }));
            Assert.That(received.Select(e => e.Type).ToArray(),
                Is.EqualTo(new[] { ListEventType.Add, ListEventType.Add, ListEventType.Replace, ListEventType.Remove }));

            handle.UnRegister();
            list.Clear();
            Assert.That(received.Count, Is.EqualTo(4));

            string[] interfaceMethods = typeof(IReadOnlyBindableList<string>).GetMethods()
                .Select(m => m.Name)
                .ToArray();
            Assert.That(interfaceMethods, Does.Not.Contain("Add"));
            Assert.That(interfaceMethods, Does.Not.Contain("Remove"));
            Assert.That(interfaceMethods, Does.Not.Contain("RemoveAt"));
            Assert.That(interfaceMethods, Does.Not.Contain("Clear"));
            Assert.That(interfaceMethods, Does.Not.Contain("UnRegisterAll"));
        }

        [Test]
        public void ReadOnlyBindableDictionaryExposesReadAndSubscribeWithoutMutators()
        {
            var dict = new BindableDictionary<string, int>();
            IReadOnlyBindableDictionary<string, int> readOnly = dict;

            var received = new List<DictEvent<string, int>>();
            IUnRegister handle = readOnly.Register(e => received.Add(e));

            dict.Add("hp", 100);
            dict["hp"] = 80;
            dict.Add("mp", 50);
            dict.Remove("mp");

            Assert.That(readOnly.Count, Is.EqualTo(1));
            Assert.That(readOnly["hp"], Is.EqualTo(80));
            Assert.That(readOnly.ContainsKey("hp"), Is.True);
            Assert.That(readOnly.TryGetValue("hp", out int hp) && hp == 80, Is.True);
            Assert.That(readOnly.Keys.ToArray(), Is.EqualTo(new[] { "hp" }));
            Assert.That(readOnly.Values.ToArray(), Is.EqualTo(new[] { 80 }));
            Assert.That(received.Select(e => e.Type).ToArray(),
                Is.EqualTo(new[] { DictEventType.Add, DictEventType.Update, DictEventType.Add, DictEventType.Remove }));

            handle.UnRegister();
            dict.Clear();
            Assert.That(received.Count, Is.EqualTo(4));

            string[] interfaceMethods = typeof(IReadOnlyBindableDictionary<string, int>).GetMethods()
                .Select(m => m.Name)
                .ToArray();
            Assert.That(interfaceMethods, Does.Not.Contain("Add"));
            Assert.That(interfaceMethods, Does.Not.Contain("Remove"));
            Assert.That(interfaceMethods, Does.Not.Contain("Clear"));
            Assert.That(interfaceMethods, Does.Not.Contain("UnRegisterAll"));
        }
    }
}
