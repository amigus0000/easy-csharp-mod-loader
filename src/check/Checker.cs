namespace EasyModLoader.Check
{
    /// <summary>Called by the loader for every mod and every library a mod brings along. Works on its own thread and never runs any of the code.</summary>
    public sealed class Checker : IChecker
    {
        public CheckResult Check(CheckJob job)
        {
            var result = new CheckResult();
            byte[] image = job.Library;
            if (image == null)
            {
                image = Compiler.Compile(job, result);
                if (image == null) return result;
                result.Original = image;
            }
            new Inspector(job, result).Run(image);
            return result;
        }
    }
}
