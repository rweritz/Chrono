import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { forkJoin, map, of } from 'rxjs';

export const API = '/api/v1';

interface SeriesMetadata {
  archived: boolean;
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
  desiredFormulaRevisionId: string | null;
  displayName?: string;
  detail?: string | null;
  attemptId?: string | null;
  attemptStatus?: string | null;
  blockingSeriesIds?: string[];
  nextRetryAt?: string | null;
  retryCount?: number;
  canRetry?: boolean;
  errorAt?: string | null;
  errorStart?: number | null;
  errorLength?: number | null;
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

export type MissingValuePolicy = 'Intersection' | 'UnionWithZero' | 'Throw';

export interface Definition {
  missingValuePolicy: MissingValuePolicy;
  desiredFormulaRevisionId: string;
  expression: string;
  unit: string;
}

export interface FormulaSave extends SeriesStatus {
  outcome: 'Accepted' | 'NoChange';
}

export interface Version {
  versionId: string;
  revisionNumber: number;
  operation: string;
  pointCount: number;
  minAt: string;
  maxAt: string;
}

export interface Origin extends Version {
  seriesId: string;
  displayName: string;
  predecessorId: string | null;
  restoredFromVersionId: string | null;
  formulaRevisionId: string | null;
  evaluatorVersion: number | null;
  expression: string | null;
  missingValuePolicy: string | null;
  inputs: FormulaInput[];
}

export interface LibraryPage {
  items: Series[];
  nextCursor: string | null;
}

export interface Column {
  id: string;
  seriesId: string;
  selection: 'FollowCurrent' | 'Pinned';
  pinnedVersionId?: string | null;
}

export interface Sheet {
  id: string;
  title: string;
  columns: Column[];
}

export interface WindowColumn extends Column, SeriesMetadata {
  resolvedVersionId: string | null;
}

export interface SheetWindow {
  columns: WindowColumn[];
  rows: { at: string; values: Partial<Record<string, number>> }[];
  nextCursor: string | null;
}

export interface Attempt {
  attemptId: string;
  status: 'Running' | 'Succeeded' | 'Failed' | 'NoChange' | 'Superseded';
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

export function readStatuses(http: HttpClient, ids: string[]) {
  if (!ids.length) return of<SeriesStatus[]>([]);
  const batches = [];
  for (let i = 0; i < ids.length; i += 100) {
    const params = { ids: ids.slice(i, i + 100).join(',') };
    batches.push(http.get<SeriesStatus[]>(API + '/series/statuses', { params }));
  }
  return forkJoin(batches).pipe(map(result => result.flat()));
}

export function diagnostic(error: unknown): string {
  if (error instanceof HttpErrorResponse && error.error?.detail) return error.error.detail;
  return 'Could not reach the Workbench API. Check the connection and try again.';
}
