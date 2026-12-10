// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Audio;
using Periapsis.Data.Parts;
using Periapsis.Data.Settings;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Plan 315: the audio decoders, the part sound parse and the census of what the install's engines declare.</summary>
public sealed class AudioTests
{
    private readonly ITestOutputHelper _out;

    public AudioTests(ITestOutputHelper output) => _out = output;

    private static byte[] Wav(ushort tag, int channels, int rate, int bits, byte[] data)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
        w.Write(36 + data.Length);
        w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
        w.Write(16);
        w.Write(tag);
        w.Write((ushort)channels);
        w.Write(rate);
        w.Write(rate * channels * bits / 8);
        w.Write((ushort)(channels * bits / 8));
        w.Write((ushort)bits);
        w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
        w.Write(data.Length);
        w.Write(data);
        return ms.ToArray();
    }

    [Fact]
    public void Wav16BitDecodesToHandValues()
    {
        var pcm = WavDecoder.Decode(Wav(1, 2, 44100, 16, new byte[] { 0x00, 0x40, 0x00, 0xC0, 0xFF, 0x7F, 0x00, 0x80 }));
        Assert.Equal(2, pcm.Channels);
        Assert.Equal(44100, pcm.SampleRate);
        Assert.Equal(2, pcm.FrameCount);
        Assert.Equal(0.5f, pcm.Samples[0], 1e-6f);
        Assert.Equal(-0.5f, pcm.Samples[1], 1e-6f);
        Assert.Equal(32767f / 32768f, pcm.Samples[2], 1e-6f);
        Assert.Equal(-1f, pcm.Samples[3], 1e-6f);
    }

    [Fact]
    public void Wav24BitAndFloatDecode()
    {
        // 24-bit: 0x400000 is half scale, 0xC00000 is minus half.
        var pcm24 = WavDecoder.Decode(Wav(1, 1, 48000, 24, new byte[] { 0x00, 0x00, 0x40, 0x00, 0x00, 0xC0 }));
        Assert.Equal(0.5f, pcm24.Samples[0], 1e-6f);
        Assert.Equal(-0.5f, pcm24.Samples[1], 1e-6f);
        var floats = new byte[8];
        BitConverter.GetBytes(0.25f).CopyTo(floats, 0);
        BitConverter.GetBytes(-0.75f).CopyTo(floats, 4);
        var f32 = WavDecoder.Decode(Wav(3, 1, 48000, 32, floats));
        Assert.Equal(0.25f, f32.Samples[0], 1e-6f);
        Assert.Equal(-0.75f, f32.Samples[1], 1e-6f);
        Assert.Equal(2.0 / 48000.0, f32.DurationSeconds, 1e-9);
    }

    [Fact]
    public void WavRejectsNonWave()
    {
        Assert.Throws<InvalidDataException>(() => WavDecoder.Decode(new byte[] { 1, 2, 3 }));
    }

    /// <summary>A one-sample PCM16 bank built from docs/08 section 2.2.1 and 2.2.2: header 0x3C, one 8-byte sample header, payload at 32-byte alignment.</summary>
    private static byte[] Bank(int channels, int freqIndex, short[] samples, int mode = 2)
    {
        var frames = samples.Length / channels;
        var headersSize = 8;
        var dataSize = (samples.Length * 2 + 31) / 32 * 32;
        var total = 0x3C + headersSize;
        total = (total + 31) / 32 * 32;
        var bytes = new byte[total + dataSize];
        bytes[0] = (byte)'F'; bytes[1] = (byte)'S'; bytes[2] = (byte)'B'; bytes[3] = (byte)'5';
        BitConverter.GetBytes(1u).CopyTo(bytes, 4);
        BitConverter.GetBytes(1u).CopyTo(bytes, 8);
        BitConverter.GetBytes((uint)(total - 0x3C)).CopyTo(bytes, 12);
        BitConverter.GetBytes(0u).CopyTo(bytes, 16);
        BitConverter.GetBytes((uint)dataSize).CopyTo(bytes, 20);
        BitConverter.GetBytes((uint)mode).CopyTo(bytes, 24);
        ulong bits = ((ulong)freqIndex << 1) | ((ulong)(channels - 1) << 5) | ((ulong)frames << 34);
        BitConverter.GetBytes(bits).CopyTo(bytes, 0x3C);
        for (var i = 0; i < samples.Length; i++)
            BitConverter.GetBytes(samples[i]).CopyTo(bytes, total + 2 * i);
        return bytes;
    }

    [Fact]
    public void Fsb5Pcm16BankDecodesToHandValues()
    {
        var bank = Fsb5Bank.Parse(Bank(2, 8, new short[] { 16384, -16384, 0, 32767 }));
        Assert.Equal(Fsb5Codec.Pcm16, bank.Codec);
        Assert.Equal(2, bank.Channels);
        Assert.Equal(44100, bank.SampleRate);
        Assert.Equal(2, bank.FrameCount);
        Assert.True(bank.TryDecodePcm16(out var pcm));
        Assert.Equal(0.5f, pcm!.Samples[0], 1e-6f);
        Assert.Equal(-0.5f, pcm.Samples[1], 1e-6f);
        Assert.Equal(32767f / 32768f, pcm.Samples[3], 1e-6f);
    }

    [Fact]
    public void Fsb5VorbisBankIsReportedNotDecoded()
    {
        var bank = Fsb5Bank.Parse(Bank(1, 9, new short[] { 1, 2, 3, 4 }, mode: 15));
        Assert.Equal(Fsb5Codec.Vorbis, bank.Codec);
        Assert.False(bank.TryDecodePcm16(out var pcm));
        Assert.Null(pcm);
    }

    [Fact]
    public void ToPcm16BytesRoundTripsAndClips()
    {
        var pcm = new PcmAudio(1, 8000, new[] { 0.5f, -0.5f, 2f, -2f });
        var b = pcm.ToPcm16Bytes();
        Assert.Equal(8, b.Length);
        Assert.InRange(BitConverter.ToInt16(b, 0), 16383, 16384);
        Assert.Equal(32767, BitConverter.ToInt16(b, 4));
        Assert.Equal(-32767, BitConverter.ToInt16(b, 6));
    }

    private const string Mainsail = @"PART
{
    name = testMain
    sound_vent_medium = engage
    sound_rocket_hard = running
    sound_vent_soft = disengage
    sound_explosion_low = flameout
    EFFECTS
    {
        Thrust
        {
            AUDIO
            {
                clip = Squad/Sounds/sound_rocket_mini
                volume = 0.0 0.0
                volume = 1.0 1.0
                pitch = 0.0 0.8
                pitch = 1.0 1.0
                loop = true
            }
        }
    }
    MODULE
    {
        name = ModuleEngines
    }
}";

    private const string Jet = @"PART
{
    name = testJet
    EFFECTS
    {
        running_thrust
        {
            AUDIO
            {
                clip = sound_jet_deep
                volume = 0.0 0.0
                volume = 0.05 0.4
                volume = 1.0 1.5
                pitch = 0.0 0.3
                pitch = 1.0 0.5
                loop = true
            }
        }
        engage
        {
            AUDIO
            {
                clip = sound_vent_medium
                volume = 0.5
                pitch = 1.0
            }
        }
    }
    MODULE
    {
        name = ModuleEnginesFX
        powerEffectName = running_thrust
        engageEffectName = engage
    }
}";

    [Fact]
    public void UnboundEffectsGroupIsNotPlayedAndLegacyKeysAre()
    {
        // The Mainsail pattern: the EFFECTS group is named by no module key, so only the legacy keys count (docs/29 section 8 question 2).
        var spec = PartSoundData.TryParse(PartDefinition.Parse(Mainsail))!;
        Assert.Equal(4, spec.Voices.Count);
        Assert.All(spec.Voices, v => Assert.False(v.FromEffects));
        var running = Assert.Single(spec.OfRole(SoundRole.Running));
        Assert.Equal("sound_rocket_hard", running.Clip);
        Assert.True(running.Loop);
        Assert.Equal("sound_vent_soft", Assert.Single(spec.OfRole(SoundRole.Disengage)).Clip);
        Assert.Equal("sound_explosion_low", Assert.Single(spec.OfRole(SoundRole.Flameout)).Clip);
    }

    [Fact]
    public void BoundEffectsGroupsParseCurvesAndConstants()
    {
        var spec = PartSoundData.TryParse(PartDefinition.Parse(Jet))!;
        var power = Assert.Single(spec.OfRole(SoundRole.Power));
        Assert.Equal("sound_jet_deep", power.Clip);
        Assert.True(power.Loop);
        Assert.Equal(3, power.Volume.Count);
        Assert.Equal(new SoundCurvePoint(0.05, 0.4), power.Volume[1]);
        var engage = Assert.Single(spec.OfRole(SoundRole.Engage));
        Assert.False(engage.Loop);
        Assert.Equal(new SoundCurvePoint(0.0, 0.5), Assert.Single(engage.Volume));
        Assert.True(spec.HasEngineLoop);
    }

    [Fact]
    public void SoundSettingsClampAndRoundTrip()
    {
        var a = new SoundSettings { Master = 1.5, Effects = -1, Ui = double.NaN };
        Assert.Equal(1.0, a.Master, 1e-9);
        Assert.Equal(0.0, a.Effects, 1e-9);
        Assert.Equal(SoundSettings.DefaultUi, a.Ui, 1e-9);
        Assert.Equal("80 %", SoundSettings.FormatPercent(0.8));

        var dir = Path.Combine(TestTemp.Root, "periapsis-audio-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "settings.json");
            var file = GameSettingsFile.Default.WithUi(new UiSettings { UiScale = 1.25 }).WithSound(new SoundSettings { Master = 0.5, Effects = 0.25, Music = 0.3 });
            GameSettingsStore.Save(file, path);
            var back = GameSettingsStore.Load(path);
            Assert.Equal(0.5, back.Sound!.Master, 1e-9);
            Assert.Equal(0.25, back.Sound.Effects, 1e-9);
            Assert.Equal(SoundSettings.DefaultUi, back.Sound.Ui, 1e-9);
            Assert.Equal(0.3, back.Sound.Music, 1e-9);
            Assert.Equal(1.25, back.Ui!.UiScale, 1e-9);
            // Another category's write carries the audio across.
            GameSettingsStore.Save(back.WithUi(new UiSettings { UiScale = 1.5 }), path);
            Assert.Equal(0.5, GameSettingsStore.Load(path).Sound!.Master, 1e-9);
            // Plan 1555: the vacuum engine gain defaults to 1, is clamped, and survives a round trip.
            Assert.Equal(1.0, back.Sound.VacuumEngineGain, 1e-9);
            Assert.Equal(1.0, new SoundSettings { VacuumEngineGain = 5 }.VacuumEngineGain, 1e-9);
            Assert.Equal(1.0, new SoundSettings { VacuumEngineGain = double.NaN }.VacuumEngineGain, 1e-9);
            GameSettingsStore.Save(back.WithSound(new SoundSettings { VacuumEngineGain = 0.3 }), path);
            Assert.Equal(0.3, GameSettingsStore.Load(path).Sound!.VacuumEngineGain, 1e-9);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void InstallCensusOfEngineSoundsAndClips()
    {
        var root = KspCorpus.InstallRootRequired;
        var parts = new List<PartDefinition>();
        foreach (var rel in new[] { "Squad/Parts", "SquadExpansion/MakingHistory/Parts", "SquadExpansion/Serenity/Parts" })
        {
            var dir = Path.Combine(root, "GameData", rel);
            if (Directory.Exists(dir))
                parts.AddRange(InstallCache.PartCatalogueFrom(dir).Catalogue.Parts);
        }
        var withSound = new List<(PartDefinition Def, PartSoundSpec Spec)>();
        foreach (var p in parts)
            if (PartSoundData.TryParse(p) is { } spec)
                withSound.Add((p, spec));
        var engines = withSound.Where(x => x.Spec.HasEngineLoop).ToList();
        _out.WriteLine($"parts read {parts.Count}; with sound {withSound.Count}; with an engine loop {engines.Count}");

        var loader = new InstallAudioLoader(root);
        var status = new SortedDictionary<string, int>();
        var clipStatus = new SortedDictionary<string, string>();
        foreach (var (_, spec) in withSound)
        {
            foreach (var v in spec.Voices.Where(v => v.Role != SoundRole.Other))
            {
                var r = loader.Load(v.Clip);
                clipStatus[v.Clip] = r.Status + " (" + r.Source + "; " + r.Detail + ")";
                status[r.Status.ToString()] = status.GetValueOrDefault(r.Status.ToString()) + 1;
            }
        }
        foreach (var kv in clipStatus)
            _out.WriteLine($"  {kv.Key}: {kv.Value}");
        foreach (var kv in status)
            _out.WriteLine($"voices {kv.Key}: {kv.Value}");

        Assert.NotEmpty(engines);
        // No clip is missing or fails to decode: a clip is loaded or is a Vorbis clip this build reports.
        Assert.DoesNotContain(clipStatus.Values, v => v.StartsWith("NotFound", StringComparison.Ordinal) || v.StartsWith("Failed", StringComparison.Ordinal));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void InstallClipsDecodeToTheirDeclaredShape()
    {
        var root = KspCorpus.InstallRootRequired;
        var loader = new InstallAudioLoader(root);

        // An embedded PCM16 clip: 7.5 s of 44.1 kHz stereo (assetprobe audiores).
        var mini = loader.Load("sound_rocket_mini");
        Assert.True(mini.IsLoaded, mini.Detail);
        Assert.Equal(2, mini.Audio!.Channels);
        Assert.Equal(44100, mini.Audio.SampleRate);
        Assert.Equal(7.5, mini.Audio.DurationSeconds, 0.01);

        // The loose copy of the same stem is a different clip (docs/29 section 8 question 5).
        var loose = loader.Load("Squad/Sounds/sound_rocket_mini");
        Assert.True(loose.IsLoaded, loose.Detail);
        Assert.Equal(48000, loose.Audio!.SampleRate);
        Assert.Equal(2.557, loose.Audio.DurationSeconds, 0.01);
        Assert.Equal(loose.Audio.FrameCount, loader.Load("Squad/Sounds/sound_rocket_mini.wav").Audio!.FrameCount);

        var spurts = loader.Load("Squad/Sounds/sound_rocket_spurts");
        Assert.True(spurts.IsLoaded, spurts.Detail);
        Assert.Equal(4.564, spurts.Audio!.DurationSeconds, 0.01);
        Assert.Equal(9.25, loader.Index.Clips["sound_rocket_spurts"].LengthSeconds, 0.01);

        // The two decoupler clips (one loose, one embedded PCM16) have the same length; their samples are reported, not asserted.
        var fireLoose = loader.Load("Squad/Sounds/sound_decoupler_fire");
        var fireEmbedded = loader.Load("sound_decoupler_fire");
        Assert.True(fireLoose.IsLoaded && fireEmbedded.IsLoaded);
        Assert.Equal(fireLoose.Audio!.FrameCount, fireEmbedded.Audio!.FrameCount);
        var diff = 0.0;
        for (var i = 0; i < fireLoose.Audio.Samples.Length; i++)
            diff = Math.Max(diff, Math.Abs(fireLoose.Audio.Samples[i] - fireEmbedded.Audio.Samples[i]));
        _out.WriteLine($"sound_decoupler_fire loose vs embedded: {fireLoose.Audio.FrameCount} frames each, max sample difference {diff}");

        // A loose 32-bit float clip and the embedded wind.
        var click = loader.Load("Squad/Sounds/sound_click_tick");
        Assert.True(click.IsLoaded);
        Assert.Equal(0.031, click.Audio!.DurationSeconds, 0.002);
        var wind = loader.Load("sound_wind_constant_gusts");
        Assert.True(wind.IsLoaded, wind.Detail);
        Assert.Equal(8.086, wind.Audio!.DurationSeconds, 0.01);

        // Embedded Vorbis clips decode (plan 399).
        var vent = loader.Load("sound_vent_soft");
        Assert.True(vent.IsLoaded, vent.Detail);
        Assert.True(vent.Audio!.DurationSeconds > 0.2);

        // The one loose Ogg file decodes through the same reader; the embedded clip of the same name is the same length.
        var oggLoose = loader.Load("Squad/Sounds/editorLoop01.ogg");
        Assert.True(oggLoose.IsLoaded, oggLoose.Detail);
        Assert.Equal(2, oggLoose.Audio!.Channels);
        Assert.Equal(loader.Index.Clips["editorLoop01"].LengthSeconds, oggLoose.Audio.DurationSeconds, 0.1);
        // Docking clips of plan 1459 (couple1 to couple8, sound_release_quick) load from the install.
        var names = Enumerable.Range(1, 8).Select(n => "couple" + n).Append("sound_release_quick").ToList();
        var dockingFailed = names.Select(n => (Name: n, Result: loader.Load(n))).Where(x => !x.Result.IsLoaded).Select(x => x.Name + ": " + x.Result.Status + " " + x.Result.Detail).ToList();
        Assert.True(dockingFailed.Count == 0, string.Join("; ", dockingFailed));
        // Stripped setup records are rebuilt from the player file: every distinct setup the banks name is found (docs/08 section 2.2.9).
        var table = SetupHeaderTable.Scan(File.ReadAllBytes(Path.Combine(root, "UnityPlayer.dll")));
        _out.WriteLine($"setup headers found {table.Count}");
        Assert.True(table.Count >= 22, "setup headers found " + table.Count);
        Assert.Equal(AudioLoadStatus.NotFound, loader.Load("no_such_clip_315").Status);

        // The index agrees with docs/08 section 2.2: 187 clips, 114 PCM16 / 73 Vorbis (two names occur in two files, so the by-name count is smaller).
        _out.WriteLine($"by-name clips {loader.Index.Clips.Count}; PCM16 {loader.Index.Clips.Values.Count(c => c.IsPcm16)}");
        Assert.InRange(loader.Index.Clips.Count, 180, 187);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void EveryEmbeddedVorbisClipDecodesToItsDeclaredLength()
    {
        var root = KspCorpus.InstallRootRequired;
        var loader = new InstallAudioLoader(root);
        int ok = 0, total = 0, loud = 0;
        var pairs = new Dictionary<(int, int), int>();
        var failures = new List<string>();
        foreach (var (name, entry) in loader.Index.Clips)
        {
            if (entry.IsPcm16)
                continue;
            total++;
            var r = loader.Load(name);
            if (!r.IsLoaded)
            {
                failures.Add(name + ": " + r.Detail);
                continue;
            }
            ok++;
            _out.WriteLine("  ok " + name + " " + r.Audio!.Channels + "ch " + r.Audio.SampleRate + " " + r.Audio.DurationSeconds.ToString("F2") + "s");
            pairs[FsbVorbis.LastBlockSizes] = pairs.GetValueOrDefault(FsbVorbis.LastBlockSizes) + 1;
            var peak = r.Audio!.Samples.Max(Math.Abs);
            Assert.True(peak <= 1.5f, name + " peak " + peak);
            if (peak > 0.01f)
                loud++;
            Assert.Equal(entry.LengthSeconds, r.Audio.DurationSeconds, 0.05);
        }
        _out.WriteLine($"Vorbis clips decoded {ok} of {total} ({loud} audible); blocksize exponents (short, long) used: " + string.Join(", ", pairs.Select(kv => $"{kv.Key} x{kv.Value}")));
        // Every embedded clip is 256 / 2048 (the first candidate): the decoded length matches the bank's frame count with it.
        Assert.Single(pairs);
        Assert.Equal((8, 11), pairs.Keys.Single());
        foreach (var f in failures)
            _out.WriteLine("  FAILED " + f);
        Assert.Empty(failures);
    }
}
