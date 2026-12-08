using System.Collections.Generic;
using System.Text;

namespace SourceGit.Commands
{
    public class Merge : Command
    {
        public Merge(string repo, string source, string mode, bool edit, bool autoStash)
        {
            WorkingDirectory = repo;
            Context = repo;

            var builder = new StringBuilder();
            builder.Append("merge --progress ");
            builder.Append(edit ? "--edit " : "--no-edit ");
            if (autoStash)
                builder.Append("--autostash ");
            builder.Append(source);
            builder.Append(' ');
            builder.Append(mode);

            Args = builder.ToString();
        }

        public Merge(string repo, List<string> targets, bool autoCommit, string strategy, bool autoStash)
        {
            WorkingDirectory = repo;
            Context = repo;

            var builder = new StringBuilder();
            builder.Append("merge --progress ");
            if (autoStash)
                builder.Append("--autostash ");
            if (!string.IsNullOrEmpty(strategy))
                builder.Append("--strategy=").Append(strategy).Append(' ');
            if (!autoCommit)
                builder.Append("--no-commit ");

            foreach (var t in targets)
            {
                builder.Append(t);
                builder.Append(' ');
            }

            Args = builder.ToString();
        }
    }
}
