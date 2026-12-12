using System.IO.Compression;
using System.Text;
using MudAdmin.Application.Tool;

namespace MudAdmin.UnitTests.Generation;

/// <summary>代码生成 zip 打包测试（条目路径层级与内容保真）。</summary>
public class GenZipPackerTests
{
    [Fact]
    public void 打包应保留目录层级与内容()
    {
        var files = new Dictionary<string, string>
        {
            ["Domain/Order.cs"] = "class Order { }",
            ["Api/OrderController.cs"] = "class OrderController { }"
        };

        var bytes = GenZipPacker.Pack(files);
        Assert.NotEmpty(bytes);

        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        Assert.Equal(2, archive.Entries.Count);

        var entity = archive.GetEntry("Domain/Order.cs");
        Assert.NotNull(entity);
        using var reader = new StreamReader(entity!.Open(), Encoding.UTF8);
        Assert.Equal("class Order { }", reader.ReadToEnd());
    }

    [Fact]
    public void 空集合应产生合法但无条目的压缩包()
    {
        var bytes = GenZipPacker.Pack(new Dictionary<string, string>());

        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        Assert.Empty(archive.Entries);
    }
}
