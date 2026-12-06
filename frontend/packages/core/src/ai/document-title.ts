/**
 * 从 AI 回答正文推导「保存为文档」的默认标题。
 *
 * 取首个非空行、去掉常见 Markdown 前缀（标题/引用/列表/加粗符号），并截断为 30 字，
 * 避免标题为空或超长；PC 与 APP 共用同一口径。
 */
export function deriveDocumentTitle(
  content: string,
  fallback = 'AI 生成文档',
): string {
  const firstLine = (content ?? '')
    .split('\n')
    .map((line) => line.replace(/^[#>*\-\s]+/, '').trim())
    .find((line) => line.length > 0);
  return (firstLine ?? fallback).slice(0, 30) || fallback;
}
