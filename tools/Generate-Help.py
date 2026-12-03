"""READMEの使用中のMarkdown書式を、配布用のHTMLへ変換する。"""

import argparse
import html
import re
from pathlib import Path
from urllib.parse import unquote, urlsplit


INLINE = re.compile(
    r"!\[(?P<imageAlt>[^\]]*)\]\((?P<imageUrl>[^)]+)\)"
    r"|\[(?P<linkText>[^\]]+)\]\((?P<linkUrl>[^)]+)\)"
    r"|`(?P<code>[^`]+)`"
    r"|\*\*(?P<strong>[^*]+)\*\*"
    r"|(?P<url>https?://[^\s<]+)"
)


def InlineHtml(text: str) -> str:
    parts = []
    position = 0
    for match in INLINE.finditer(text):
        parts.append(html.escape(text[position : match.start()]))
        if match.group("imageUrl") is not None:
            parts.append(
                f'<img src="{html.escape(match.group("imageUrl"), quote=True)}" '
                f'alt="{html.escape(match.group("imageAlt"), quote=True)}">'
            )
        elif match.group("linkUrl") is not None:
            parts.append(
                f'<a href="{html.escape(match.group("linkUrl"), quote=True)}">'
                f'{html.escape(match.group("linkText"))}</a>'
            )
        elif match.group("code") is not None:
            parts.append(f'<code>{html.escape(match.group("code"))}</code>')
        elif match.group("strong") is not None:
            parts.append(f'<strong>{html.escape(match.group("strong"))}</strong>')
        else:
            url = match.group("url")
            parts.append(f'<a href="{html.escape(url, quote=True)}">{html.escape(url)}</a>')
        position = match.end()
    parts.append(html.escape(text[position:]))
    return "".join(parts)


def MarkdownHtml(markdown: str) -> str:
    output = []
    paragraph = []
    listKind = None

    def CloseParagraph() -> None:
        if paragraph:
            content = ""
            for index, line in enumerate(paragraph):
                if index:
                    content += "<br>\n" if paragraph[index - 1].endswith("  ") else " "
                content += InlineHtml(line.strip())
            output.append(f"<p>{content}</p>")
            paragraph.clear()

    def CloseList() -> None:
        nonlocal listKind
        if listKind:
            output.append(f"</{listKind}>")
            listKind = None

    for line in markdown.splitlines():
        if not line.strip():
            CloseParagraph()
            CloseList()
            continue
        heading = re.fullmatch(r"(#{1,6})\s+(.+)", line)
        if heading:
            CloseParagraph()
            CloseList()
            level = len(heading.group(1))
            output.append(f"<h{level}>{InlineHtml(heading.group(2))}</h{level}>")
            continue
        item = re.fullmatch(r"(-|\d+\.)\s+(.+)", line)
        if item:
            CloseParagraph()
            kind = "ul" if item.group(1) == "-" else "ol"
            if listKind != kind:
                CloseList()
                output.append(f"<{kind}>")
                listKind = kind
            output.append(f"<li>{InlineHtml(item.group(2))}</li>")
            continue
        if line.startswith(("```", "> ", "| ")):
            raise ValueError(f"未対応のMarkdown書式です: {line}")
        CloseList()
        paragraph.append(line)

    CloseParagraph()
    CloseList()
    return "\n".join(output)


def ValidateLocalLinks(document: str, outputPath: Path) -> None:
    for reference in re.findall(r'(?:src|href)="([^"]+)"', document):
        reference = html.unescape(reference)
        if reference.startswith("#") or urlsplit(reference).scheme:
            continue
        target = outputPath.parent / unquote(urlsplit(reference).path)
        if target != outputPath and not target.is_file():
            raise FileNotFoundError(f"ヘルプ内のリンク先が見つかりません: {reference}")


def Main() -> None:
    parser = argparse.ArgumentParser(description="READMEからHTMLヘルプを生成します。")
    parser.add_argument("inputPath", type=Path)
    parser.add_argument("outputPath", type=Path)
    args = parser.parse_args()

    body = MarkdownHtml(args.inputPath.read_text(encoding="utf-8"))
    document = f"""<!doctype html>
<!-- README.mdから自動生成。本文はREADME.mdを編集してください。 -->
<html lang="ja">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>VideoQualityAnalyzer ヘルプ</title>
  <style>
    body {{ max-width: 900px; margin: 2rem auto; padding: 0 1.25rem; color: #222; font: 16px/1.7 "Yu Gothic UI", Meiryo, sans-serif; }}
    h1, h2 {{ line-height: 1.35; }}
    h1 {{ font-size: 1.7rem; }}
    h2 {{ margin-top: 2rem; border-bottom: 1px solid #ccc; font-size: 1.3rem; }}
    img {{ display: block; max-width: 100%; height: auto; margin: 1rem 0; }}
    li {{ margin: .45rem 0; }}
    a {{ color: #0755a0; }}
    code {{ padding: .1rem .25rem; background: #f0f2f5; }}
  </style>
</head>
<body>
{body}
</body>
</html>
"""
    ValidateLocalLinks(document, args.outputPath)
    args.outputPath.write_text(document, encoding="utf-8")
    print("Generated help from README.")


if __name__ == "__main__":
    Main()
