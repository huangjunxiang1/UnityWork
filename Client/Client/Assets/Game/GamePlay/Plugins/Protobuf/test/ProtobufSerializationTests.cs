using System.IO;
using NUnit.Framework;
using ProtoBuf;

namespace PB.Tests
{
    public class ProtobufSerializationTests
    {
        [ProtoContract]
        public sealed class Payload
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

            Serializer.NonGeneric.Serialize(stream, sent);
            stream.Position = 0;
            Serializer.NonGeneric.Deserialize(received.GetType(), stream, received);

            Assert.That(received.Number, Is.EqualTo(sent.Number));
            Assert.That(received.Text, Is.EqualTo(sent.Text));
        }

        [Test]
        public void UnknownFieldBetweenKnownFieldsIsSkipped()
        {
            byte[] bytes =
            {
                0x08, 0x2A,              // Field 1, varint 42
                0x1A, 0x02, 0xDE, 0xAD,  // Unknown field 3, two bytes
                0x12, 0x01, 0x41         // Field 2, string "A"
            };
            using var stream = new MemoryStream(bytes);

            var received = Serializer.Deserialize<Payload>(stream);

            Assert.That(received.Number, Is.EqualTo(42));
            Assert.That(received.Text, Is.EqualTo("A"));
        }
    }
}
