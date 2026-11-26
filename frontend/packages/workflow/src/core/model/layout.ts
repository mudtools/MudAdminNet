/**
 * 兼容用竖向坐标布局。
 *
 * 设计器与预览均不读取坐标；这里只为导出/旧消费方生成确定性的 `coordinate`。
 */
import type { BranchStep, FlowDocument, FlowStep } from './types.js';

export interface Point {
  x: number;
  y: number;
}

const MAIN_X = 600;
const STEP_GAP = 120;
const BRANCH_GAP = 220;
const BRANCH_TAIL_GAP = 60;
const START_Y = 60;

export function branchStartCode(step: BranchStep): string {
  return step.startCode || step.id;
}

export function branchEndCode(step: BranchStep): string {
  return step.endCode || `gw_${step.id}_end`;
}

/** 节点 `"x,y"` */
export function nodeCoordinate(point: Point): string {
  return `${Math.round(point.x)},${Math.round(point.y)}`;
}

/** 跳转 `"x1,y1;x2,y2|textX,textY"` */
export function edgeCoordinate(source: Point, target: Point): string {
  const textX = Math.round((source.x + target.x) / 2);
  const textY = Math.round((source.y + target.y) / 2);
  return `${Math.round(source.x)},${Math.round(source.y)};${Math.round(target.x)},${Math.round(target.y)}|${textX},${textY}`;
}

/** 生成文档内全部节点的坐标映射（含隐式 start/end） */
export function buildCoordinateMap(document: FlowDocument): Map<string, Point> {
  const map = new Map<string, Point>();
  map.set(document.startCode || 'start', { x: MAIN_X, y: START_Y });
  map.set(document.applicant.id || 'apply', {
    x: MAIN_X,
    y: START_Y + STEP_GAP,
  });
  const nextY = placeSteps(document.steps, MAIN_X, START_Y + STEP_GAP * 2, map);
  map.set(document.endCode || 'end', { x: MAIN_X, y: nextY });
  return map;
}

function placeSteps(
  steps: FlowStep[],
  x: number,
  startY: number,
  map: Map<string, Point>,
): number {
  let y = startY;
  for (const step of steps) {
    if (step.kind === 'approval') {
      map.set(step.id, { x, y });
      y += STEP_GAP;
      continue;
    }
    const startCode = branchStartCode(step);
    map.set(startCode, { x, y });
    let branchTailY = y;
    const count = step.branches.length;
    step.branches.forEach((branch, index) => {
      const offset = (index - (count - 1) / 2) * BRANCH_GAP;
      const branchY = placeSteps(branch.steps, x + offset, y + STEP_GAP, map);
      branchTailY = Math.max(branchTailY, branchY);
    });
    y = branchTailY + BRANCH_TAIL_GAP;
    map.set(branchEndCode(step), { x, y });
    y += STEP_GAP;
  }
  return y;
}
