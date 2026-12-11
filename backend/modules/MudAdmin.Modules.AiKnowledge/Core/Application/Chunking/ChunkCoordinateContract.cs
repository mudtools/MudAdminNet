using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 块坐标契约自检：对策略产出的块逐条校验不变量，违反即抛领域异常。
/// <para>
/// 由 <see cref="KnowledgeChunker"/> 在 <c>Ai:Rag:ChunkCoordinateStrict=true</c> 时对每次索引执行，
/// 比"启动期抽样"更强（覆盖每一份文档、每一种策略），且不需要额外的宿主接线。
/// </para>
/// </summary>
internal static class ChunkCoordinateContract
{
    public static void Verify(string fullText, IReadOnlyList<TextChunk> chunks)
    {
        for (var index = 0; index < chunks.Count; index++)
        {
            var chunk = chunks[index];
            // 允许零长块：纯图形/印章区域经语义占位后区间为空（BUG-01），但其 Content 也必须为空；
            // 有正文的块仍必须满足 End > Start，否则就是坐标错位。
            if (chunk.StartPosition < 0 || chunk.EndPosition < chunk.StartPosition
                || chunk.EndPosition > fullText.Length)
            {
                throw new DomainException(
                    $"分块 #{index} 的坐标区间 [{chunk.StartPosition}, {chunk.EndPosition}) 非法");
            }
            if (chunk.EndPosition > chunk.StartPosition && chunk.Text.Length == 0)
            {
                throw new DomainException($"分块 #{index} 的坐标区间非空但正文为空，坐标契约被破坏");
            }

            var body = fullText[chunk.StartPosition..chunk.EndPosition];
            var expected = chunk.PrefixText.Length == 0 ? body : chunk.PrefixText + body;
            if (!string.Equals(chunk.Text, expected, StringComparison.Ordinal))
            {
                throw new DomainException($"分块 #{index} 的正文与坐标区间不一致（坐标契约被破坏）");
            }

            if (index > 0 && chunk.StartPosition < chunks[index - 1].StartPosition)
            {
                throw new DomainException($"分块 #{index} 的起始偏移回退，块顺序与文档顺序不一致");
            }
        }
    }
}
