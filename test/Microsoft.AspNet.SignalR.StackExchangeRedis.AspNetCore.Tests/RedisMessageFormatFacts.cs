// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

using System;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Microsoft.AspNet.SignalR.Messaging;
using Xunit;

namespace Microsoft.AspNet.SignalR.StackExchangeRedis.Tests
{
    /// <summary>
    /// Pins the bytes the backplane puts on Redis. .NET Framework and .NET 10 servers share one Redis during a
    /// migration, so this format must never change.
    /// </summary>
    public class RedisMessageFormatFacts
    {
        private static readonly TraceSource Trace = new TraceSource("RedisMessageFormatFacts");

        [Fact]
        public void ToBytesIsALengthPrefixedScaleoutMessage()
        {
            var messages = new[] { new Message("source", "key", "value") };

            var bytes = RedisMessage.ToBytes(messages);

            // [int32 little endian length][ScaleoutMessage bytes]
            var length = BitConverter.ToInt32(bytes, 0);
            Assert.Equal(bytes.Length - 4, length);

            var scaleoutMessage = ScaleoutMessage.FromBytes(bytes.Skip(4).ToArray());
            var message = Assert.Single(scaleoutMessage.Messages);
            Assert.Equal("source", message.Source);
            Assert.Equal("key", message.Key);
            Assert.Equal("value", message.GetString());
        }

        [Fact]
        public void FromBytesReadsThePayloadPublishedByTheLuaScript()
        {
            // The Lua script in RedisMessageBus.Send publishes: newId .. ' ' .. ARGV[1]
            var argument = RedisMessage.ToBytes(new[] { new Message("s", "k", "hello") });
            var payload = Encoding.ASCII.GetBytes("18446744073709551615 ").Concat(argument).ToArray();

            var redisMessage = RedisMessage.FromBytes(payload, Trace);

            Assert.Equal(ulong.MaxValue, redisMessage.Id);
            Assert.Equal("hello", Assert.Single(redisMessage.ScaleoutMessage.Messages).GetString());
        }

        [Fact]
        public void FromBytesRejectsAPayloadWithoutAnId()
        {
            Assert.Throws<System.IO.EndOfStreamException>(() => RedisMessage.FromBytes(Encoding.ASCII.GetBytes("123"), Trace));
        }
    }
}
