export function formLabelCol(width = 100): { style: { width: string } } {
  return { style: { width: `${width}px` } };
}

export const FORM_LABEL_COL = formLabelCol();
