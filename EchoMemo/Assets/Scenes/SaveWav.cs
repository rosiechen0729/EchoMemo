using System;
using System.IO;
using UnityEngine;

public static class SaveWav
{
    const int HEADER_SIZE = 44;

    public static byte[] Save(string filename, AudioClip clip)
    {
        if (clip == null) return null;

        using (MemoryStream stream = new MemoryStream())
        {
            int channels = clip.channels;
            int sampleRate = clip.frequency;
            int samples = clip.samples;

            float[] samplesData = new float[samples * channels];
            clip.GetData(samplesData, 0);

            byte[] bytesData = ConvertAudioClipDataToInt16ByteArray(samplesData);

            WriteHeader(stream, clip, bytesData.Length);

            stream.Write(bytesData, 0, bytesData.Length);

            return stream.ToArray();
        }
    }

    private static byte[] ConvertAudioClipDataToInt16ByteArray(float[] data)
    {
        int rescaleFactor = 32767;
        byte[] byteData = new byte[data.Length * 2];

        for (int i = 0; i < data.Length; i++)
        {
            short value = (short)(data[i] * rescaleFactor);
            byte[] bytes = BitConverter.GetBytes(value);
            bytes.CopyTo(byteData, i * 2);
        }

        return byteData;
    }

    private static void WriteHeader(Stream stream, AudioClip clip, int dataLength)
    {
        int hz = clip.frequency;
        short channels = (short)clip.channels;
        short bitsPerSample = 16;

        stream.Seek(0, SeekOrigin.Begin);

        byte[] riff = System.Text.Encoding.UTF8.GetBytes("RIFF");
        stream.Write(riff, 0, 4);

        byte[] chunkSize = BitConverter.GetBytes(dataLength + HEADER_SIZE - 8);
        stream.Write(chunkSize, 0, 4);

        byte[] wave = System.Text.Encoding.UTF8.GetBytes("WAVE");
        stream.Write(wave, 0, 4);

        byte[] fmt = System.Text.Encoding.UTF8.GetBytes("fmt ");
        stream.Write(fmt, 0, 4);

        byte[] subChunk1 = BitConverter.GetBytes(16);
        stream.Write(subChunk1, 0, 4);

        byte[] audioFormat = BitConverter.GetBytes((short)1);
        stream.Write(audioFormat, 0, 2);

        byte[] numChannels = BitConverter.GetBytes(channels);
        stream.Write(numChannels, 0, 2);

        byte[] sampleRate = BitConverter.GetBytes(hz);
        stream.Write(sampleRate, 0, 4);

        byte[] byteRate = BitConverter.GetBytes(hz * channels * bitsPerSample / 8);
        stream.Write(byteRate, 0, 4);

        byte[] blockAlign = BitConverter.GetBytes((short)(channels * bitsPerSample / 8));
        stream.Write(blockAlign, 0, 2);

        byte[] bps = BitConverter.GetBytes(bitsPerSample);
        stream.Write(bps, 0, 2);

        byte[] datastring = System.Text.Encoding.UTF8.GetBytes("data");
        stream.Write(datastring, 0, 4);

        byte[] subChunk2 = BitConverter.GetBytes(dataLength);
        stream.Write(subChunk2, 0, 4);
    }
}