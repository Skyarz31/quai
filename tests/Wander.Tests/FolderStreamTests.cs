using System;
using System.IO;
using Wander.Services;
using Xunit;

namespace Wander.Tests;

public class FolderStreamTests
{
    [Fact]
    public void The_hidden_data_of_a_folder_follows_its_copy()
    {
        string dir = Directory.CreateTempSubdirectory("wander-tests-").FullName;
        try
        {
            string from = Directory.CreateDirectory(Path.Combine(dir, "from", "folder")).FullName, to = Path.Combine(dir, "to");
            File.WriteAllText(Path.Combine(from, "a.txt"), "a");
            File.WriteAllText(from + ":note", "kept");
            var job = new OperationJob(OpKind.Copy, new[] { from }, to);
            FileOperations.Run(job);
            Assert.Equal(JobState.Done, job.State);
            Assert.Equal("kept", File.ReadAllText(Path.Combine(to, "folder") + ":note"));
        }
        finally { Directory.Delete(dir, true); }
    }
}
