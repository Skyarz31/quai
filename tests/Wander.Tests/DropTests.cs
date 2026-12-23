using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using Wander.Services;
using Xunit;

namespace Wander.Tests;

/// <summary>Files dropped from a program that does not have them on the disk, and files dropped into an archive.</summary>
[Collection("alone")]
public class DropTests
{
    /// <summary>What Outlook or a browser gives: a list of names, then the content of each one.</summary>
    private sealed class Outside : System.Runtime.InteropServices.ComTypes.IDataObject
    {
        private readonly (string Name, byte[] Data)[] _files;
        private readonly short _list = (short)System.Windows.DataFormats.GetDataFormat("FileGroupDescriptorW").Id, _content = (short)System.Windows.DataFormats.GetDataFormat("FileContents").Id;
        public Outside(params (string, byte[])[] files) => _files = files;

        public int QueryGetData(ref FORMATETC f) => f.cfFormat == _list || f.cfFormat == _content ? 0 : unchecked((int)0x80040064);
        public void GetData(ref FORMATETC f, out STGMEDIUM m)
        {
            m = default;
            if (f.cfFormat == _list)
            {
                var d = new byte[4 + 592 * _files.Length];
                BitConverter.TryWriteBytes(d, _files.Length);
                for (int i = 0; i < _files.Length; i++) Encoding.Unicode.GetBytes(_files[i].Name).CopyTo(d, 4 + i * 592 + 72);
                m.tymed = TYMED.TYMED_HGLOBAL; m.unionmember = Marshal.AllocHGlobal(d.Length); Marshal.Copy(d, 0, m.unionmember, d.Length);
                return;
            }
            if (f.cfFormat != _content) throw new COMException("", unchecked((int)0x80040064));
            CreateStreamOnHGlobal(IntPtr.Zero, true, out var s);
            var data = _files[f.lindex].Data;
            s.Write(data, data.Length, IntPtr.Zero);
            m.tymed = TYMED.TYMED_ISTREAM; m.unionmember = Marshal.GetIUnknownForObject(s);
        }
        public void GetDataHere(ref FORMATETC f, ref STGMEDIUM m) => throw new NotImplementedException();
        public int GetCanonicalFormatEtc(ref FORMATETC a, out FORMATETC b) { b = a; return 1; }
        public void SetData(ref FORMATETC f, ref STGMEDIUM m, bool release) => throw new NotImplementedException();
        public IEnumFORMATETC EnumFormatEtc(DATADIR d) => throw new NotImplementedException();
        public int DAdvise(ref FORMATETC f, ADVF a, IAdviseSink s, out int c) { c = 0; return 1; }
        public void DUnadvise(int c) { }
        public int EnumDAdvise(out IEnumSTATDATA? e) { e = null; return 1; }
        [DllImport("ole32.dll")] private static extern int CreateStreamOnHGlobal(IntPtr h, bool delete, out IStream s);
    }

    [Fact]
    public void Files_of_another_program_are_received_and_cannot_leave_their_folder()
    {
        Exception? failed = null;
        var th = new Thread(() =>
        {
            try
            {
                var big = Enumerable.Range(0, 200_000).Select(i => (byte)i).ToArray();
                var data = new System.Windows.DataObject(new Outside(("Re: report?.msg", new byte[] { 1, 2 }), ("Re: report?.msg", new byte[] { 3 }), (@"..\..\evil.txt", new byte[] { 4 }), (@"sub\photo.jpg", big)));
                Assert.True(VirtualDrop.Has(data));
                var got = VirtualDrop.Save(data);
                string dir = VirtualDrop.FolderOf(got)!;
                Assert.NotNull(dir);
                Assert.Equal(new byte[] { 1, 2 }, File.ReadAllBytes(Path.Combine(dir, "Re_ report_.msg")));
                Assert.Equal(new byte[] { 4 }, File.ReadAllBytes(Path.Combine(dir, "evil.txt")));
                Assert.Equal(big, File.ReadAllBytes(Path.Combine(dir, "sub", "photo.jpg")));
                Assert.Equal(4, Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length);
                Assert.Contains("ZoneId=3", File.ReadAllText(Path.Combine(dir, "evil.txt") + ":Zone.Identifier"));
                VirtualDrop.Forget(dir);
                Assert.False(Directory.Exists(dir));
                Assert.Null(VirtualDrop.FolderOf(new[] { @"C:\Users\x\file.txt" }));
            }
            catch (Exception ex) { failed = ex; }
        });
        th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
        if (failed != null) throw new Xunit.Sdk.XunitException(failed.ToString());
    }

    [Fact]
    public void Files_go_into_an_archive_without_touching_what_it_holds()
    {
        using var t = new TempDir();
        string zip = t.Combine("a.zip");
        using (var za = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            za.Comment = "kept";
            foreach (var n in new[] { "docs/one.txt", "top.txt" }) using (var w = new StreamWriter(za.CreateEntry(n).Open())) w.Write("old " + n);
        }
        byte[] before = File.ReadAllBytes(zip);
        t.Write("in/one.txt", "new one"); t.Write("in/folder/two.txt", "two");
        var job = ArchiveJobs.Add(new[] { t.Combine("in", "one.txt"), t.Combine("in", "folder") }, zip + @"\docs");
        FileOperations.Run(job);
        Assert.Equal(JobState.Done, job.State);
        using (var za = ZipFile.OpenRead(zip))
        {
            string Text(string n) { using var r = new StreamReader(za.GetEntry(n)!.Open()); return r.ReadToEnd(); }
            Assert.Equal("kept", za.Comment);
            Assert.Equal("old docs/one.txt", Text("docs/one.txt")); Assert.Equal("old top.txt", Text("top.txt"));
            Assert.Equal("new one", Text("docs/one (2).txt")); Assert.Equal("two", Text("docs/folder/two.txt"));
        }
        Assert.Equal(before.Take(60), File.ReadAllBytes(zip).Take(60));
        Assert.True(File.Exists(t.Combine("in", "one.txt")));
        Assert.Empty(Directory.GetFiles(t.Path, "*.tmp"));

        // not an archive Wander understands: left exactly as it was
        byte[] odd = new byte[] { 9, 9, 9 }.Concat(before).ToArray();
        File.WriteAllBytes(zip, odd);
        var no = ArchiveJobs.Add(new[] { t.Combine("in", "one.txt") }, zip);
        FileOperations.Run(no);
        Assert.Equal(JobState.Failed, no.State);
        Assert.Equal(odd, File.ReadAllBytes(zip));
        Assert.Empty(Directory.GetFiles(t.Path, "*.tmp"));
    }
}
