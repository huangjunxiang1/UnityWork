using System.IO;
using NUnit.Framework;
using ProtoBuf;

namespace PB.Tests
{
    public class ProtobufSerializationTests
    {
        [ProtoContract]
        public sealed class Payload : ProtobufMessage
        {
            [ProtoMember(1)]
            public int Number { get; set; }

            [ProtoMember(2)]
            public string Text { get; set; }
        }

        [Test]
        public void RuntimeTypeRoundTripPopulatesExistingInstance()
        {
            var sent = new Payload { Number = -123, Text = "共享数据" };
            var received = new Payload();
            using var stream = new MemoryStream();

            sent.Write(stream);
            stream.Position = 0;
            received.Read(stream);

            Assert.That(received.Number, Is.EqualTo(sent.Number));
            Assert.That(received.Text, Is.EqualTo(sent.Text));
        }

        [Test]
        public void UnknownFieldSurvivesPayloadRoundTrip()
        {
            byte[] bytes =
            {
                0x08, 0x2A,              // Field 1, varint 42
                0x1A, 0x02, 0xDE, 0xAD,  // Unknown field 3, two bytes
                0x12, 0x01, 0x41         // Field 2, string "A"
            };
            using var stream = new MemoryStream(bytes);

            var received = new Payload();
            received.Read(stream);

            Assert.That(received.Number, Is.EqualTo(42));
            Assert.That(received.Text, Is.EqualTo("A"));
            using var output = new MemoryStream();
            received.Write(output);
            output.Position = 0;
            var newer = Serializer.Deserialize<NewerPayload>(output);
            CollectionAssert.AreEqual(new byte[] { 0xDE, 0xAD }, newer.Extra);
        }

        [ProtoContract]
        public sealed class NewerPayload
        {
            [ProtoMember(3)] public byte[] Extra { get; set; }
        }
    }
}
