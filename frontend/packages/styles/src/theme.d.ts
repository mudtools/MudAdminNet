export declare function parseDesignTokens(css: string): Map<string, string>;
export declare function readDesignToken(
  tokens: ReadonlyMap<string, string>,
  name: string,
): string;
export declare const brandTokens: {
  chartPalette: string[];
  cyan: string;
  danger: string;
  gradientEnd: string;
  neutral: string;
  primary: string;
  primaryHover: string;
  purple: string;
  statusPalette: string[];
  success: string;
  surface: string;
  warning: string;
};
