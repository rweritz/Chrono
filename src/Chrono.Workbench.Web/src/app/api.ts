import { HttpErrorResponse } from '@angular/common/http';

export const API = '/api/v1';

interface SeriesMetadata {
  kind: 'Source' | 'Derived';
  freshness: 'Current' | 'Recalculating' | 'Failed' | 'Stale' | null;
  currentVersionId: string | null;
  displayName: string;
  unit: string;
  period: string;
}

export interface Series extends SeriesMetadata {
  id: string;
  formulaName: string;
}

export interface SeriesStatus {
  seriesId: string;
  freshness: SeriesMetadata['freshness'];
  currentVersionId: string | null;
  desiredFormulaRevisionId: string;
  detail?: string;
}

export interface FormulaDiagnostic {
  start: number;
  length: number;
  message: string;
  at?: string;
}

interface FormulaInput {
  seriesId: string;
  formulaName: string;
  versionId: string;
}

export interface FormulaPreview {
  diagnostics: FormulaDiagnostic[];
  points: { at: string; value: number }[];
  inputs: FormulaInput[];
  unit: string;
  period: string;
}

export interface Definition {
  desiredFormulaRevisionId: string;
  expression: string;
  unit: string;
}

export interface FormulaSave extends SeriesStatus {
  outcome: 'Accepted' | 'NoChange';
}

export interface Origin {
  versionId: string;
  formulaRevisionId: string;
  evaluatorVersion: number;
  expression: string;
  inputs: FormulaInput[];
}

export interface LibraryPage {
  items: Series[];
  nextCursor: string | null;
}

export interface Column {
  id: string;
  seriesId: string;
  selection: 'FollowCurrent';
}

export interface Sheet {
  id: string;
  title: string;
  columns: Column[];
}

export interface SheetWindow {
  columns: (Column & SeriesMetadata & { resolvedVersionId: string | null })[];
  rows: { at: string; values: Partial<Record<string, number>> }[];
  nextCursor: string | null;
}

export interface Attempt {
  attemptId: string;
  status: 'Running' | 'Succeeded' | 'Failed';
  detail?: string;
}

export const periods = new Map([
  ['NonStandard', 'Irregular'],
  ['FiveMinutes', '5 minutes'],
  ['QuaterHour', '15 minutes'],
  ['HalfHour', '30 minutes'],
  ['Hour', 'Hourly'],
  ['HalfDay', '12 hours'],
  ['Day', 'Daily'],
  ['Week', 'Weekly'],
  ['Month', 'Monthly'],
  ['QuaterYear', 'Quarterly'],
  ['HalfYear', '6 months'],
  ['Year', 'Yearly']
]);

export function diagnostic(error: unknown): string {
  if (error instanceof HttpErrorResponse && error.error?.detail) return error.error.detail;
  return 'Could not reach the Workbench API. Check the connection and try again.';
}
