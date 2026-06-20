#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
remove_white_bg.py — 去除 WebP 动画的白色背景（含动画帧、时长、循环）

适用：桌宠精灵图常带纯白背景，导入前用本脚本把白底转透明，
     同时平滑处理抗锯齿白边（光晕），避免抠图后边缘发白。

原理：
  - 对每一帧，按像素「最亮通道」判断白度；
  - 高于 hi 阈值 → 完全透明（纯白背景）；
  - 低于 lo 阈值 → 保持原 alpha（彩色内容）；
  - 介于之间   → 按 (hi - 白度)/(hi - lo) 线性渐变 alpha（去光晕）。
  - 用 flood-fill 从图像四角仅移除「连通到边缘」的白区，
    不会误删精灵内部的白色（如眼白、高光）——除非加 --no-fill。

用法：
  python remove_white_bg.py <输入webp或目录> [-o 输出] [--hi 245] [--lo 200]
                                     [--no-fill] [--inplace]

依赖：pip install pillow numpy

示例：
  # 单个文件，输出到同目录 _透明.webp
  python tools/remove_white_bg.py assets/sprites/idle/idle.webp

  # 整个 sprites 目录递归处理所有 webp，原地替换（保留 .bak 备份）
  python tools/remove_white_bg.py assets/sprites --inplace

  # 自定义阈值（背景偏灰时调低 lo）
  python tools/remove_white_bg.py cat.webp -o cat_t.webp --hi 240 --lo 180
"""

from __future__ import annotations

import argparse
import os
import shutil
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageSequence


def _alpha_from_whiteness(rgba: np.ndarray, hi: int, lo: int) -> np.ndarray:
    """Compute a new alpha channel that suppresses near-white pixels smoothly."""
    rgb = rgba[..., :3].astype(np.int16)
    # Whiteness = the minimum channel (high when all channels are bright).
    whiteness = rgb.min(axis=2)  # 0..255

    new_alpha = rgba[..., 3].astype(np.int16).copy()

    # Pure white background → fully transparent.
    white_mask = whiteness >= hi
    new_alpha[white_mask] = 0

    # Anti-aliased edge band (lo..hi): fade out proportional to whiteness.
    edge = (whiteness > lo) & (whiteness < hi)
    if edge.any():
        ramp = (hi - whiteness[edge]).astype(np.float32) / (hi - lo)  # 0..1
        new_alpha[edge] = (new_alpha[edge].astype(np.float32) * ramp).astype(np.int16)

    return np.clip(new_alpha, 0, 255).astype(np.uint8)


def _flood_mask(white_alpha: np.ndarray) -> np.ndarray:
    """Return a boolean mask of transparent pixels reachable from the border
    (so only the connected background is removed, not interior whites)."""
    from collections import deque

    h, w = white_alpha.shape
    reachable = np.zeros((h, w), dtype=bool)
    q = deque()

    # Seed from all four edges where the pixel is transparent (background).
    for x in range(w):
        if white_alpha[0, x] == 0 and not reachable[0, x]:
            reachable[0, x] = True; q.append((0, x))
        if white_alpha[h - 1, x] == 0 and not reachable[h - 1, x]:
            reachable[h - 1, x] = True; q.append((h - 1, x))
    for y in range(h):
        if white_alpha[y, 0] == 0 and not reachable[y, 0]:
            reachable[y, 0] = True; q.append((y, 0))
        if white_alpha[y, w - 1] == 0 and not reachable[y, w - 1]:
            reachable[y, w - 1] = True; q.append((y, w - 1))

    # BFS through transparent (background) pixels only.
    while q:
        y, x = q.popleft()
        for ny, nx in ((y - 1, x), (y + 1, x), (y, x - 1), (y, x + 1)):
            if 0 <= ny < h and 0 <= nx < w and not reachable[ny, nx] and white_alpha[ny, nx] == 0:
                reachable[ny, nx] = True
                q.append((ny, nx))

    return reachable


def remove_white_webp(in_path: Path, out_path: Path, hi: int, lo: int, fill: bool) -> None:
    img = Image.open(in_path)
    base_info = {"loop": img.info.get("loop", 0)}

    frames, durations = [], []
    for frame in ImageSequence.Iterator(img):
        durations.append(frame.info.get("duration", 100))
        rgba = np.array(frame.convert("RGBA"))
        new_alpha = _alpha_from_whiteness(rgba, hi, lo)

        if fill:
            # Keep only the border-connected background transparent;
            # restore interior pixels that happen to be near-white.
            reachable = _flood_mask(new_alpha)
            restore_mask = ~reachable & (new_alpha == 0)
            new_alpha[restore_mask] = rgba[restore_mask, 3]

        rgba[..., 3] = new_alpha
        frames.append(Image.fromarray(rgba, mode="RGBA"))

    out_path.parent.mkdir(parents=True, exist_ok=True)
    frames[0].save(
        out_path, format="WEBP", save_all=True,
        append_images=frames[1:],
        duration=durations, loop=base_info["loop"],
        disposal=2, quality=90,
    )
    print(f"  ✓ {in_path.name}  ({len(frames)} frames) → {out_path}")


def main() -> int:
    ap = argparse.ArgumentParser(description="Remove white background from (animated) WebP sprites.")
    ap.add_argument("input", help="A .webp file or a directory to scan recursively.")
    ap.add_argument("-o", "--output", help="Output file (single input) or directory. Default: <name>_透明.webp.")
    ap.add_argument("--hi", type=int, default=245, help="Whiteness above this → fully transparent (0-255).")
    ap.add_argument("--lo", type=int, default=200, help="Whiteness below this → keep original alpha (0-255).")
    ap.add_argument("--no-fill", action="store_true", help="Remove ALL near-white pixels (skip flood-fill; may erase interior whites).")
    ap.add_argument("--inplace", action="store_true", help="Replace originals; keep a .bak backup.")
    args = ap.parse_args()

    src = Path(args.input)
    if not src.exists():
        print(f"找不到: {src}", file=sys.stderr)
        return 1

    fill = not args.no_fill
    targets = []
    if src.is_dir():
        targets = sorted(src.rglob("*.webp"))
        if not targets:
            print(f"目录中没有 .webp 文件: {src}", file=sys.stderr)
            return 1
        print(f"发现 {len(targets)} 个 webp，开始处理（fill={fill}, hi={args.hi}, lo={args.lo}）…")
    else:
        targets = [src]

    for t in targets:
        if args.inplace:
            bak = t.with_suffix(t.suffix + ".bak")
            if not bak.exists():
                shutil.copy2(t, bak)
            remove_white_webp(t, t, args.hi, args.lo, fill)
        else:
            if args.output and src.is_file():
                out = Path(args.output)
            else:
                out = t.with_name(t.stem + "_透明" + t.suffix)
            remove_white_webp(t, out, args.hi, args.lo, fill)

    print("完成。")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
