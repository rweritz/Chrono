import { HttpErrorResponse } from '@angular/common/http';

export const API = '/api/v1';

export interface Series {
  id: string;
  displayName: string;
  unit: string;
  period: string;
  currentVersionId: string | null;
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
  columns: (Column & Omit<Series, 'id'> & { resolvedVersionId: string | null })[];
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
