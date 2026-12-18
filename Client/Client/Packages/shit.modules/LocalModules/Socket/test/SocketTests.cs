using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using NUnit.Framework;
using System.IO;
using System.Text;

namespace SocketTests
{
    public class TransportTests
    {
        [Message(1323192946)]
        public class Packet : Message
        {
            public string Text { get; set; }
            public override void Write(Stream stream)
            {
                using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
                writer.Write(Text ?? "");
            }
            public override void Read(Stream stream)
            {
                using var reader = new BinaryReader(stream, Encoding.UTF8, true);
                Text = reader.ReadString();
            }
        }

        [Message(42)]
        public sealed class SmallPacket : Packet { }

        [SetUp]
        public void SetUp()
        {
            if (Game.World != null) Assert.Ignore("Requires an inactive game.");
            MessageParser.Parse(new List<Type> { typeof(Packet), typeof(SmallPacket) });
        }

        [TearDown]
        public void TearDown()
        {
            if (Game.World == null) MessageParser.Parse(Game.Types.types ?? new List<Type>());
        }

        [Test]
        public async Task TcpRoundTripKeepsHeaderAndPayload()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                using var client = new STCP((IPEndPoint)listener.LocalEndpoint);
                var accept = listener.AcceptTcpClientAsync();
                Assert.IsTrue(await client.Connect());
                using var server = new STCP(await accept);
                await Exchange(client, server);
            }
            finally { listener.Stop(); }
        }

        [Test]
        public async Task UdpRoundTripKeepsHeaderAndPayload()
        {
            using var a = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            using var b = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            a.Connect((IPEndPoint)b.Client.LocalEndPoint);
            b.Connect((IPEndPoint)a.Client.LocalEndPoint);
            using var sender = new SUDP(a);
            using var receiver = new SUDP(b);
            await Exchange(sender, receiver);
        }

        static async Task Exchange(SBaseNet sender, SBaseNet receiver)
        {
            var done = new TaskCompletionSource<Message>(TaskCreationOptions.RunContinuationsAsynchronously);
            receiver.onMessage += message => done.TrySetResult(message);
            receiver.Work();
            sender.Work();
            var packet = new Packet { Text = "测试", rpc = long.MaxValue, actorId = -12345678901L, error = "错误" };
            sender.Send(packet);
            packet.Text = "changed";
            Assert.AreSame(done.Task, await Task.WhenAny(done.Task, Task.Delay(3000)));
            var received = (Packet)await done.Task;
            Assert.AreEqual("测试", received.Text);
            Assert.AreEqual(packet.rpc, received.rpc);
            Assert.AreEqual(packet.actorId, received.actorId);
            Assert.AreEqual(packet.error, received.error);
        }

        [Test]
        public void LegacyRejectsWideCommandsAndDisconnectsOnce()
        {
            using var a = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            a.Connect((IPEndPoint)a.Client.LocalEndPoint);
            using var sender = new SUDP(a, CommandFormat.LegacyInt16);
            int count = 0;
            sender.onDisconnect += () => count++;
            Assert.Throws<OverflowException>(() => sender.Send(new Packet()));
            sender.Send(new SmallPacket());
            sender.DisConnect();
            sender.DisConnect();
            Assert.AreEqual(1, count);
        }
    }
}
