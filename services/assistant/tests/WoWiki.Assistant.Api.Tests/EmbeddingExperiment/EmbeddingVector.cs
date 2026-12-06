namespace WoWiki.Assistant.Api.Tests.EmbeddingExperiment;

internal sealed class EmbeddingVector
{
    private readonly double[] _unitValues;

    private EmbeddingVector(double[] unitValues)
    {
        _unitValues = unitValues;
    }

    internal int Dimensions => _unitValues.Length;

    internal static EmbeddingVector Create(float[] values)
    {
        if (values.Length == 0 || values.Any(value => !float.IsFinite(value)))
        {
            throw new InvalidDataException("An embedding must contain finite values.");
        }

        var length = Math.Sqrt(values.Sum(value => (double)value * value));
        if (length == 0)
        {
            throw new InvalidDataException("An embedding must have nonzero length.");
        }

        return new EmbeddingVector(values.Select(value => value / length).ToArray());
    }

    internal double CosineSimilarity(EmbeddingVector other)
    {
        if (Dimensions != other.Dimensions)
        {
            throw new InvalidDataException("Embedding dimensions must agree.");
        }

        var similarity = 0d;
        for (var index = 0; index < Dimensions; index++)
        {
            similarity += _unitValues[index] * other._unitValues[index];
        }

        return similarity;
    }
}
