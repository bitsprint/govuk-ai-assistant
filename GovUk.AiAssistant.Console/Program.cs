
using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Extensions.AI;

var endpoint = new Uri("https://ai-govuk-assistant-dev.openai.azure.com/");

const string deploymentName = "text-embedding-3-small";

using IEmbeddingGenerator<string, Embedding<float>> generator =
    new AzureOpenAIClient(
        endpoint,
        new DefaultAzureCredential())
    .GetEmbeddingClient(deploymentName)
    .AsIEmbeddingGenerator();

const string query = "When can I retire?";

string[] documents =
[
    "What is the UK State Pension age?",
    "How do I claim my State Pension?",
    "How do I renew my driving licence?",
    "What is the weather like today?"
];

var queryVector = await generator.GenerateVectorAsync(query);

System.Console.WriteLine($"Query: {query}");
System.Console.WriteLine($"Dimensions: {queryVector.Length}");
System.Console.WriteLine();


var results = new List<(string Document, double Score)>();

foreach (var document in documents)
{
    var documentVector =
        await generator.GenerateVectorAsync(document);

    var similarity = CosineSimilarity(
        queryVector.Span,
        documentVector.Span);

    results.Add((document, similarity));
}

const int topK = 2;

var retrievedDocuments = results
    .OrderByDescending(x => x.Score)
    .Take(topK)
    .ToArray();

System.Console.WriteLine($"Top {topK} results:");

foreach (var result in retrievedDocuments)
{
    System.Console.WriteLine(
        $"{result.Score:F4} | {result.Document}");
}


static double CosineSimilarity(
    ReadOnlySpan<float> a,
    ReadOnlySpan<float> b)
{
    double dotProduct = 0;
    double magnitudeA = 0;
    double magnitudeB = 0;

    for (int i = 0; i < a.Length; i++)
    {
        dotProduct += (double)a[i] * b[i];
        magnitudeA += (double)a[i] * a[i];
        magnitudeB += (double)b[i] * b[i];
    }

    return dotProduct / (Math.Sqrt(magnitudeA) * Math.Sqrt(magnitudeB));
}
