namespace IgdrasilEngine.Engine.Bifrost.Forge;

internal static class ForgeRenderResourceDependencies
{
    internal static IEnumerable<(string Before,string After)> Build(IReadOnlyList<ForgeRenderSubmission> submissions)
    {
        var passes = submissions.SelectMany(submission => submission.Pipeline.Plan.Passes.Select(pass =>
            (Submission:submission,Pass:pass,Execution:pass.Execution ?? new Primitives.Shaders.ShaderPassExecution()))).ToArray();
        foreach (var reader in passes)
        {
            var inputNames = new[] { reader.Execution.InputColor,reader.Execution.InputDepth,reader.Execution.InputIds }.Concat(reader.Execution.TextureInputs.Select(input => input.Target));
            foreach (var inputName in inputNames)
            {
                if (inputName is null) continue;
                var input = reader.Submission.Pipeline.ResolveTarget(inputName);
                var output = reader.Submission.Pipeline.ResolveTarget(reader.Execution.Target,reader.Submission.WindowTarget);
                if (ReferenceEquals(input,output) && reader.Execution.Draw != Primitives.Shaders.ShaderPassDrawMode.Compute)
                    throw new ArgumentException($"Pass '{reader.Pass.Name}' samples its output through aliased external targets.");
                foreach (var writer in passes)
                {
                    if (ReferenceEquals(writer.Submission.Pipeline,reader.Submission.Pipeline)) continue;
                    if (ReferenceEquals(input,writer.Submission.Pipeline.ResolveTarget(writer.Execution.Target,writer.Submission.WindowTarget)))
                        yield return (writer.Submission.Key + "/" + writer.Pass.Name,reader.Submission.Key + "/" + reader.Pass.Name);
                }
            }
        }
    }
}
