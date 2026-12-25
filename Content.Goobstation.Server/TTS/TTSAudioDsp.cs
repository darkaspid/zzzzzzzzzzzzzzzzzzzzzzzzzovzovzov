using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Content.Goobstation.Server.TTS;

/// <summary>
/// DSP chain for 16-bit PCM WAV. Runs on the server, so clients only have to play the result.
/// </summary>
public static class TTSAudioDsp
{
    public static bool IsWav(byte[] data)
    {
        return data.Length > 44 && data.AsSpan(0, 4).SequenceEqual("RIFF"u8) && data.AsSpan(8, 4).SequenceEqual("WAVE"u8);
    }

    /// <summary>
    /// Applies the effects. Returns the input untouched if it is not a WAV we understand.
    /// </summary>
    public static byte[] Process(byte[] wav, TTSEffects fx, int seed, string speaker, float intensity = 1.75f)
    {
        if (!TryDecode(wav, out var samples, out var rate))
            return wav;

        bool Has(TTSEffects flag) => (fx & flag) != 0;
        var random = new Random(seed);

        // Нормализуем интенсивность относительно дефолтного 1.75f, чтобы не перегружать эффекты.
        var scale = Math.Clamp(intensity / 1.75f, 0.35f, 1.8f);

        samples = ApplySpeakerStyle(samples, rate, speaker);

        // 1. Базовая подача: высота, темп, крик, шёпот.
        if (Has(TTSEffects.Zombie))
        {
            samples = Resample(samples, rate, 0.82f - (scale - 1f) * 0.03f, 0.03f * scale, 3.8f);
            SubHarmonicGrowl(samples, rate, 0.22f * scale);
        }
        else if (Has(TTSEffects.Drunk))
        {
            // Пьяный голос: чуть медленнее, плавающий тон и «смазанные» согласные.
            samples = ResampleSlurred(samples, rate, 0.93f, 0.055f * scale);
            Filter(samples, rate, FilterType.LowPass, 3400f, 0.7f);
        }

        if (Has(TTSEffects.Shouting))
        {
            Filter(samples, rate, FilterType.HighPass, 170f, 0.75f);
            Peak(samples, rate, 1900f, 1.4f, 4.5f * scale);
            Peak(samples, rate, 3200f, 1.6f, 3.0f * scale);
            Distort(samples, 1.35f + 0.2f * scale, 0.95f);
            Gain(samples, 1.18f);
        }

        if (Has(TTSEffects.Whisper))
        {
            Filter(samples, rate, FilterType.HighPass, 520f, 0.75f);
            Rasp(samples, random, Math.Min(0.85f, 0.58f * scale));
            Gain(samples, 0.68f);
        }

        // 2. Физиологические состояния (дрожь, хрип, слабость).
        if (Has(TTSEffects.Cold))
            Tremolo(samples, rate, 12.5f, Math.Min(0.8f, 0.45f * scale));

        if (Has(TTSEffects.Jittering))
            Tremolo(samples, rate, 8.5f, Math.Min(0.85f, 0.55f * scale));

        if (Has(TTSEffects.Stunned))
        {
            Tremolo(samples, rate, 5.5f, Math.Min(0.75f, 0.35f * scale));
            StutterDropouts(samples, rate, random, 0.25f * scale);
        }

        if (Has(TTSEffects.Wounded) && !Has(TTSEffects.Critical))
        {
            Tremolo(samples, rate, 3.8f, Math.Min(0.5f, 0.22f * scale));
            Rasp(samples, random, Math.Min(0.55f, 0.20f * scale));
            Gain(samples, 0.9f);
        }

        if (Has(TTSEffects.Parched) || Has(TTSEffects.Zombie) || Has(TTSEffects.BloodLoss))
        {
            var raspAmt = Has(TTSEffects.Zombie) ? 0.65f : 0.32f;
            Rasp(samples, random, Math.Min(0.9f, raspAmt * scale));
        }

        if (Has(TTSEffects.Critical))
        {
            Filter(samples, rate, FilterType.LowPass, 1950f, 0.7f);
            Tremolo(samples, rate, 4.2f, Math.Min(0.7f, 0.35f * scale));
            Rasp(samples, random, Math.Min(0.75f, 0.35f * scale));
            Gain(samples, 0.62f);
        }
        else if (Has(TTSEffects.Asleep))
        {
            Filter(samples, rate, FilterType.LowPass, 1600f, 0.7f);
            Gain(samples, 0.52f);
        }

        // 3. Огонь и синтетика.
        if (Has(TTSEffects.OnFire))
        {
            Distort(samples, 1.9f * scale, 0.9f);
            AddFireCrackle(samples, rate, random, 0.28f * scale);
        }

        if (Has(TTSEffects.Silicon))
        {
            Filter(samples, rate, FilterType.HighPass, 210f, 0.75f);
            Peak(samples, rate, 2200f, 1.5f, 4.0f);
            Filter(samples, rate, FilterType.LowPass, 5200f, 0.75f);
            RingModulate(samples, rate, 44f, Math.Min(0.42f, 0.26f * scale));
            MultiTapDelay(samples, rate, new[] { (0.0075f, 0.34f), (0.0118f, 0.24f) });
            BitCrush(samples, 10);
        }

        // 4. Преграды перед ртом (маски, противогазы, шлемы).
        if (Has(TTSEffects.GasMask))
        {
            Filter(samples, rate, FilterType.HighPass, 240f, 0.8f);
            Peak(samples, rate, 920f, 2.4f, 5.5f); // Резиновый носовой резонанс клапана.
            Filter(samples, rate, FilterType.LowPass, 1850f, 0.85f);
            Echo(samples, rate, 0.0045f, 0.38f);
            Gain(samples, 1.15f);
        }
        else if (Has(TTSEffects.Mask))
        {
            Filter(samples, rate, FilterType.LowPass, 2750f, 0.7f);
        }

        if (Has(TTSEffects.Helmet))
        {
            Filter(samples, rate, FilterType.HighPass, 150f, 0.7f);
            Peak(samples, rate, 580f, 2.0f, 4.0f); // Резонанс закрытого забрала.
            Filter(samples, rate, FilterType.LowPass, 2350f, 0.9f);
            MultiTapDelay(samples, rate, new[] { (0.006f, 0.28f), (0.013f, 0.18f) });
        }

        // 5. Дыхание (после масок, чтобы звук регулятора шёл из-под шлема/маски).
        if (Has(TTSEffects.Internals) || Has(TTSEffects.Exhausted) || Has(TTSEffects.StaminaCrit) || Has(TTSEffects.Suffocating) || Has(TTSEffects.Critical))
        {
            var heavy = Has(TTSEffects.StaminaCrit) || Has(TTSEffects.Suffocating) || Has(TTSEffects.Critical);
            var breathVol = heavy ? 0.12f : 0.065f;
            samples = Breathe(samples, rate, random, breathVol, Has(TTSEffects.Internals));
        }

        // 6. Акустика окружения и рация.
        if (Has(TTSEffects.InContainer))
        {
            // Гулкий металлический ящик / шкафчик.
            Peak(samples, rate, 310f, 3.2f, 7.5f);
            Filter(samples, rate, FilterType.LowPass, 920f, 0.8f);
            Filter(samples, rate, FilterType.LowPass, 920f, 0.7f);
            MultiTapDelay(samples, rate, new[] { (0.011f, 0.35f), (0.019f, 0.26f), (0.029f, 0.18f) });
        }

        if (Has(TTSEffects.Vacuum) && !Has(TTSEffects.Radio))
        {
            // Почти полная потеря среды передачи: глухой, очень тихий остаточный звук.
            Filter(samples, rate, FilterType.LowPass, 420f, 0.75f);
            Filter(samples, rate, FilterType.LowPass, 420f, 0.75f);
            Gain(samples, 0.38f);
        }

        if (Has(TTSEffects.WhisperFar))
        {
            Filter(samples, rate, FilterType.LowPass, 1050f, 0.7f);
            Gain(samples, 0.62f);
        }

        if (Has(TTSEffects.Radio))
        {
            Filter(samples, rate, FilterType.HighPass, 480f, 0.85f);
            Peak(samples, rate, 1650f, 1.8f, 5.5f);
            Filter(samples, rate, FilterType.LowPass, 2900f, 0.9f);
            Distort(samples, 1.65f, 0.85f);
            samples = RadioFrame(samples, rate, random);
        }

        // Убираем DC-смещение и мягко ограничиваем пики, чтобы избежать цифрового хрипа.
        RemoveDcOffset(samples);
        SoftLimit(samples);

        var outRate = Math.Min(rate, Has(TTSEffects.Radio) ? 12000 : 16000);
        if (outRate != rate)
        {
            Filter(samples, rate, FilterType.LowPass, outRate * 0.44f, 0.7f);
            samples = Resample(samples, rate, (float) rate / outRate, 0f, 0f);
            SoftLimit(samples);
        }

        return Encode(samples, outRate);
    }

    private static float[] ApplySpeakerStyle(float[] samples, int rate, string speaker)
    {
        if (samples.Length == 0)
            return samples;

        var lower = speaker.ToLowerInvariant();
        uint hash = 2166136261u;
        foreach (var c in lower)
            hash = (hash ^ c) * 16777619u;

        var ratio = 0.94f + ((hash >> 24) & 0xff) / 255f * 0.12f;
        var gain = 0.92f + ((hash >> 16) & 0xff) / 255f * 0.16f;
        var wobbleHz = 0.2f + ((hash >> 8) & 0xff) / 255f * 1.8f;

        switch (lower)
        {
            case "glados":
                ratio = 1.12f;
                gain = 1.08f;
                wobbleHz = 0.35f;
                RingModulate(samples, rate, 96f, 0.16f);
                Filter(samples, rate, FilterType.HighPass, 180f, 0.8f);
                Filter(samples, rate, FilterType.LowPass, 6200f, 0.75f);
                break;
            case "gage":
                ratio = 0.84f;
                gain = 1.12f;
                wobbleHz = 0.45f;
                Filter(samples, rate, FilterType.LowPass, 4200f, 0.72f);
                Tremolo(samples, rate, 2f, 0.12f);
                break;
            case "jaina":
                ratio = 1.08f;
                gain = 1.02f;
                break;
        }

        if (ratio is < 0.995f or > 1.005f)
            samples = Resample(samples, rate, ratio, 0.008f, wobbleHz);

        Gain(samples, gain);
        return samples;
    }

    private enum FilterType
    {
        LowPass,
        HighPass,
        BandPass,
    }

    private static void Filter(float[] s, int rate, FilterType type, float cutoff, float q)
    {
        var w = 2 * MathF.PI * Math.Clamp(cutoff, 20f, rate * 0.45f) / rate;
        var cos = MathF.Cos(w);
        var alpha = MathF.Sin(w) / (2 * Math.Max(0.1f, q));

        float b0, b1, b2;
        switch (type)
        {
            case FilterType.LowPass:
                b0 = (1 - cos) * 0.5f;
                b1 = 1 - cos;
                b2 = b0;
                break;
            case FilterType.HighPass:
                b0 = (1 + cos) * 0.5f;
                b1 = -(1 + cos);
                b2 = b0;
                break;
            default: // BandPass
                b0 = alpha;
                b1 = 0f;
                b2 = -alpha;
                break;
        }

        var a0 = 1 + alpha;
        var a1 = -2 * cos;
        var a2 = 1 - alpha;

        RunBiquad(s, b0, b1, b2, a0, a1, a2);
    }

    private static void Peak(float[] s, int rate, float freq, float q, float gainDb)
    {
        var w = 2 * MathF.PI * Math.Clamp(freq, 20f, rate * 0.45f) / rate;
        var cos = MathF.Cos(w);
        var alpha = MathF.Sin(w) / (2 * Math.Max(0.1f, q));
        var a = MathF.Pow(10f, gainDb / 40f);

        var b0 = 1 + alpha * a;
        var b1 = -2 * cos;
        var b2 = 1 - alpha * a;
        var a0 = 1 + alpha / a;
        var a1 = -2 * cos;
        var a2 = 1 - alpha / a;

        RunBiquad(s, b0, b1, b2, a0, a1, a2);
    }

    private static void RunBiquad(float[] s, float b0, float b1, float b2, float a0, float a1, float a2)
    {
        float x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var x = s[i];
            var y = (b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2) / a0;
            (x2, x1, y2, y1) = (x1, x, y1, y);
            s[i] = y;
        }
    }

    private static void Gain(float[] s, float gain)
    {
        for (var i = 0; i < s.Length; i++)
            s[i] *= gain;
    }

    private static void Tremolo(float[] s, int rate, float frequency, float depth)
    {
        for (var i = 0; i < s.Length; i++)
            s[i] *= 1 - depth * 0.5f * (1 + MathF.Sin(2 * MathF.PI * frequency * i / rate));
    }

    private static void RingModulate(float[] s, int rate, float frequency, float mix)
    {
        for (var i = 0; i < s.Length; i++)
            s[i] *= 1 - mix + mix * MathF.Sin(2 * MathF.PI * frequency * i / rate);
    }

    private static void Echo(float[] s, int rate, float seconds, float feedback)
    {
        var delay = Math.Max(1, (int) (seconds * rate));
        for (var i = delay; i < s.Length; i++)
            s[i] += s[i - delay] * feedback;
    }

    private static void MultiTapDelay(float[] s, int rate, (float seconds, float gain)[] taps)
    {
        var copy = (float[]) s.Clone();
        foreach (var (seconds, gain) in taps)
        {
            var delay = Math.Max(1, (int) (seconds * rate));
            for (var i = delay; i < s.Length; i++)
                s[i] += copy[i - delay] * gain;
        }
    }

    private static void Distort(float[] s, float drive, float output = 0.85f)
    {
        var norm = MathF.Tanh(drive);
        for (var i = 0; i < s.Length; i++)
            s[i] = MathF.Tanh(s[i] * drive) / norm * output;
    }

    private static void BitCrush(float[] s, int bits)
    {
        var steps = MathF.Pow(2f, bits - 1);
        for (var i = 0; i < s.Length; i++)
            s[i] = MathF.Round(s[i] * steps) / steps;
    }

    private static void SubHarmonicGrowl(float[] s, int rate, float mix)
    {
        // Низкий утробный призвук на основе выпрямленной и отфильтрованной огибающей.
        var lp = 0f;
        var alpha = 2 * MathF.PI * 160f / rate;
        alpha = alpha / (1 + alpha);

        for (var i = 0; i < s.Length; i++)
        {
            var rect = MathF.Abs(s[i]) * (s[i] >= 0 ? 1f : -0.4f);
            lp += alpha * (rect - lp);
            s[i] = s[i] * (1f - mix * 0.25f) + lp * mix;
        }
    }

    private static void Rasp(float[] s, Random random, float amount)
    {
        var envelope = 0f;
        var prevNoise = 0f;
        for (var i = 0; i < s.Length; i++)
        {
            envelope = envelope * 0.99f + MathF.Abs(s[i]) * 0.01f;
            var white = random.NextSingle() * 2 - 1;
            var colored = white * 0.7f + prevNoise * 0.3f;
            prevNoise = white;
            s[i] = s[i] * (1 - amount * 0.28f) + colored * envelope * amount;
        }
    }

    private static void AddFireCrackle(float[] s, int rate, Random random, float amount)
    {
        var roar = 0f;
        var crackleDecay = 0f;
        var crackleFreq = 0f;

        for (var i = 0; i < s.Length; i++)
        {
            var white = random.NextSingle() * 2 - 1;
            roar = roar * 0.96f + white * 0.04f; // Низкий гул пламени.

            // Редкие резкие щелчки искр.
            if (random.NextSingle() < 35f / rate)
            {
                crackleDecay = 0.6f + random.NextSingle() * 0.4f;
                crackleFreq = (random.NextSingle() > 0.5f ? 1f : -1f);
            }

            var pop = crackleDecay * crackleFreq * (0.5f + 0.5f * white);
            crackleDecay *= 0.92f;
            crackleFreq = -crackleFreq;

            s[i] += (roar * 0.9f + pop * 0.65f) * amount;
        }
    }

    private static void StutterDropouts(float[] s, int rate, Random random, float severity)
    {
        var fadeSamples = Math.Max(1, (int) (rate * 0.012f));
        var pos = (int) (rate * 0.15f);
        while (pos + fadeSamples * 4 < s.Length)
        {
            if (random.NextSingle() < 0.35f * severity)
            {
                var dropLen = (int) (rate * (0.03f + random.NextSingle() * 0.04f));
                var end = Math.Min(s.Length, pos + dropLen);
                for (var i = pos; i < end; i++)
                {
                    var t = (float) (i - pos) / Math.Max(1, end - pos);
                    var duck = 1f - 0.75f * MathF.Sin(MathF.PI * t);
                    s[i] *= duck;
                }
                pos = end + (int) (rate * 0.18f);
            }
            else
            {
                pos += (int) (rate * 0.12f);
            }
        }
    }

    private static float[] Resample(float[] s, int rate, float ratio, float wobble, float wobbleHz)
    {
        ratio = Math.Max(0.2f, ratio);
        var result = new List<float>((int) (s.Length / ratio) + 16);
        var position = 0f;
        var i = 0;
        while (position < s.Length - 1)
        {
            var index = (int) position;
            result.Add(float.Lerp(s[index], s[index + 1], position - index));
            position += ratio * (1 + wobble * MathF.Sin(2 * MathF.PI * wobbleHz * i++ / rate));
        }

        return result.ToArray();
    }

    private static float[] ResampleSlurred(float[] s, int rate, float baseRatio, float wobble)
    {
        var result = new List<float>((int) (s.Length / baseRatio) + 16);
        var position = 0f;
        var i = 0;
        while (position < s.Length - 1)
        {
            var index = (int) position;
            result.Add(float.Lerp(s[index], s[index + 1], position - index));
            var t = (float) i++ / rate;
            var mod = 0.65f * MathF.Sin(2 * MathF.PI * 0.75f * t) + 0.35f * MathF.Sin(2 * MathF.PI * 1.35f * t);
            position += baseRatio * (1 + wobble * mod);
        }

        return result.ToArray();
    }

    // Реалистичное дыхание/всхлип (с формантной фильтрацией и щелчком регулятора для internals).
    private static float[] Breathe(float[] s, int rate, Random random, float volume, bool regulator)
    {
        var preLen = (int) (rate * 0.28f);
        var postLen = (int) (rate * 0.38f);
        var result = new float[preLen + s.Length + postLen];
        s.CopyTo(result, preLen);

        var preBuf = GenerateBreath(preLen, rate, random, volume * 0.9f, inhale: true, regulator: false);
        var postBuf = GenerateBreath(postLen, rate, random, volume, inhale: false, regulator: regulator);

        preBuf.CopyTo(result, 0);
        postBuf.CopyTo(result, preLen + s.Length);
        return result;
    }

    private static float[] GenerateBreath(int length, int rate, Random random, float volume, bool inhale, bool regulator)
    {
        var buf = new float[length];
        for (var i = 0; i < length; i++)
        {
            var t = (float) i / length;
            // Вдох быстрее к концу, выдох затухает плавнее.
            var env = inhale ? MathF.Pow(t, 0.7f) * MathF.Sin(MathF.PI * t) : MathF.Pow(1f - t, 0.6f) * MathF.Sin(MathF.PI * t);
            buf[i] = (random.NextSingle() * 2 - 1) * env * volume * 3.2f;
        }

        Filter(buf, rate, FilterType.BandPass, inhale ? 1150f : 820f, 1.3f);

        if (regulator && length > rate * 0.05f)
        {
            // Короткий пневматический щелчок клапана в начале выдоха.
            var clickLen = Math.Min(length, (int) (rate * 0.018f));
            for (var i = 0; i < clickLen; i++)
            {
                var env = 1f - (float) i / clickLen;
                buf[i] += MathF.Sin(2 * MathF.PI * 340f * i / rate) * env * volume * 1.4f;
            }
        }

        return buf;
    }

    // Рация: squelch-щелчки по краям, эфирный треск и лёгкий роджер-бип.
    private static float[] RadioFrame(float[] s, int rate, Random random)
    {
        var pad = (int) (rate * 0.10f);
        var click = (int) (rate * 0.032f);
        var result = new float[s.Length + pad * 2];
        s.CopyTo(result, pad);

        var squelchBuf = new float[result.Length];
        for (var i = 0; i < result.Length; i++)
        {
            var white = random.NextSingle() * 2 - 1;
            // Фоновое шипение + редкий эфирный треск.
            var crackle = random.NextSingle() < 0.0025f ? (random.NextSingle() * 2 - 1) * 0.14f : 0f;
            squelchBuf[i] = white * 0.014f + crackle;

            if (i < click)
            {
                var env = 1f - (float) i / click;
                squelchBuf[i] += white * 0.18f * env;
            }
            else if (i >= result.Length - click)
            {
                var t = i - (result.Length - click);
                var env = (float) t / click;
                squelchBuf[i] += white * 0.16f * (1f - env * 0.4f);
                // Короткий чистый сигнал окончания передачи (roger chirp).
                if (t < click * 0.65f)
                    squelchBuf[i] += MathF.Sin(2 * MathF.PI * 1650f * t / rate) * 0.07f;
            }
        }

        Filter(squelchBuf, rate, FilterType.BandPass, 1550f, 0.9f);
        for (var i = 0; i < result.Length; i++)
            result[i] += squelchBuf[i];

        return result;
    }

    private static void RemoveDcOffset(float[] s)
    {
        if (s.Length == 0)
            return;

        var mean = 0f;
        for (var i = 0; i < s.Length; i++)
            mean += s[i];
        mean /= s.Length;

        for (var i = 0; i < s.Length; i++)
            s[i] -= mean;
    }

    private static void SoftLimit(float[] s)
    {
        const float threshold = 0.85f;
        const float headroom = 0.14f;
        for (var i = 0; i < s.Length; i++)
        {
            var x = s[i];
            var abs = MathF.Abs(x);
            if (abs > threshold)
            {
                var limited = threshold + headroom * MathF.Tanh((abs - threshold) / headroom);
                s[i] = MathF.CopySign(limited, x);
            }
        }
    }

    public static bool TryDecode(byte[] wav, out float[] samples, out int rate)
    {
        samples = Array.Empty<float>();
        rate = 0;
        if (!IsWav(wav))
            return false;

        var channels = 0;
        var bits = 0;
        var format = 0;
        var offset = 12;
        while (offset + 8 <= wav.Length)
        {
            var id = wav.AsSpan(offset, 4);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(offset + 4));
            var body = offset + 8;

            if (id.SequenceEqual("fmt "u8) && body + 16 <= wav.Length)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(body));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(body + 2));
                rate = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(body + 4));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(body + 14));
            }
            else if (id.SequenceEqual("data"u8))
            {
                if (format != 1 || bits != 16 || channels is < 1 or > 2 || rate <= 0)
                    return false;

                // Streaming encoders may write a bogus size, so clamp to what is really there.
                var length = (int) Math.Min(size, wav.Length - body);
                samples = new float[length / (2 * channels)];
                for (var i = 0; i < samples.Length; i++)
                {
                    var sum = 0f;
                    for (var c = 0; c < channels; c++)
                        sum += BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(body + (i * channels + c) * 2)) / 32768f;

                    samples[i] = sum / channels;
                }

                return samples.Length > 1;
            }

            var next = (long) body + size + (size & 1);
            if (next > wav.Length)
                break;
            offset = (int) next;
        }

        return false;
    }

    public static byte[] Encode(float[] samples, int rate)
    {
        var stream = new MemoryStream(44 + samples.Length * 2);
        var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + samples.Length * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short) 1);
        writer.Write((short) 1);
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short) 2);
        writer.Write((short) 16);
        writer.Write("data"u8);
        writer.Write(samples.Length * 2);
        foreach (var sample in samples)
            writer.Write((short) (Math.Clamp(sample, -1f, 1f) * short.MaxValue));

        writer.Flush();
        return stream.ToArray();
    }
}
