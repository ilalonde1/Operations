using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Loop;

namespace Kor.Operations.Framework.Cli;

public static partial class Program
{
    private static int LoopVerb(string[] args, TextWriter output, TextWriter error, BrainDb? db)
    {
        var session = BrainStore.CurrentSession();
        return new LoopCommand(new SqlLoopStore(db, session)).Run(args.Skip(1).Where(a => a != "--hook").ToArray(), output, error, session, Environment.CurrentDirectory);
    }
}
