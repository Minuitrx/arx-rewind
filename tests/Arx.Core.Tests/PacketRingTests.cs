using Arx.Core.Replay;

namespace Arx.Core.Tests;

public class PacketRingTests
{
    private sealed class Collector : IPacketSink
    {
        public readonly List<(PacketHeader Header, byte[] Data)> Packets = [];
        public void OnPacket(in PacketHeader header, ReadOnlySpan<byte> payload) => Packets.Add((header, payload.ToArray()));
    }

    [Fact]
    public void Un_producteur_et_un_consommateur_paralleles_ne_perdent_ni_ne_corrompent_rien()
    {
        using var ring = new PacketRing(256 * 1024);
        var collector = new Collector();
        var reader = new Thread(() => { while (ring.Drain(collector, TimeSpan.FromMilliseconds(50))) { } });
        reader.Start();

        const int count = 20_000;
        for (int i = 0; i < count; i++)
        {
            byte[] data = Fake.Payload(i, 4 + i * 37 % 9000);
            Assert.True(ring.TryWrite(Fake.Header(i, data.Length), data, TimeSpan.FromSeconds(10)));
        }
        ring.Complete();
        Assert.True(reader.Join(TimeSpan.FromSeconds(30)));

        Assert.Equal(count, collector.Packets.Count);
        for (int i = 0; i < count; i++)
        {
            Assert.Equal(i * 1500L, collector.Packets[i].Header.Pts);
            Assert.Equal(Fake.Payload(i, 4 + i * 37 % 9000), collector.Packets[i].Data);
        }
        Assert.InRange(ring.PeakUsage, 1, ring.Capacity);
    }

    [Fact]
    public void Un_anneau_plein_refuse_apres_le_delai_puis_repart()
    {
        using var ring = new PacketRing(64 * 1024);
        byte[] data = new byte[20_000];
        int accepted = 0;
        while (ring.TryWrite(Fake.Header(accepted, data.Length), data, TimeSpan.Zero)) accepted++;
        Assert.InRange(accepted, 2, 3);

        var collector = new Collector();
        ring.Drain(collector, TimeSpan.Zero);
        Assert.Equal(accepted, collector.Packets.Count);
        Assert.True(ring.TryWrite(Fake.Header(0, data.Length), data, TimeSpan.Zero));
    }

    [Fact]
    public void Un_paquet_vide_est_transmis()
    {
        using var ring = new PacketRing(64 * 1024);
        Assert.True(ring.TryWrite(Fake.Header(0, 0), [], TimeSpan.Zero));
        var collector = new Collector();
        ring.Drain(collector, TimeSpan.Zero);
        Assert.Empty(Assert.Single(collector.Packets).Data);
    }
}
