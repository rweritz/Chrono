import { HttpClient, HttpErrorResponse, HttpResponse } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal } from '@angular/core';
import { catchError, firstValueFrom, forkJoin, of, repeat, timer } from 'rxjs';
import { API, Column, SeriesStatus, Sheet, SheetWindow, diagnostic } from './api';

export interface Range {
  from?: string;
  to?: string;
}

type LayoutEdit =
  | { kind: 'add'; column: Column }
  | { kind: 'move'; column: Column; offset: -1 | 1 }
  | { kind: 'remove'; column: Column }
  | { kind: 'select'; column: Column };

// Replay only the user's operation, preserving unrelated changes and repeated series.
function applyEdit(saved: Column[], edit: LayoutEdit): Column[] | null {
  const { column } = edit;
  const columns = [...saved];
  const index = columns.findIndex(c => c.id === column.id);
  if (edit.kind === 'add') return index < 0 ? [...columns, column] : null;
  if (index < 0 || columns[index].seriesId !== column.seriesId) return null;
  if (edit.kind === 'select') {
    columns[index] = column;
  } else if (edit.kind === 'remove') {
    columns.splice(index, 1);
  } else {
    const target = index + edit.offset;
    if (target < 0 || target >= columns.length) return null;
    [columns[index], columns[target]] = [columns[target], columns[index]];
  }
  return columns;
}

// One request chain at a time. Only display acknowledged layouts, never speculative edits.
@Injectable()
export class SheetStore {
  private readonly http = inject(HttpClient);
  private etag = '';
  private readonly cursors: string[] = [];
  private firstPage?: SheetWindow;

  readonly layout = signal<Sheet | null>(null);
  readonly page = signal<SheetWindow | null>(null);
  readonly busy = signal(false);
  readonly pendingColumn = signal<(SeriesStatus & { displayName: string }) | null>(null);
  readonly conflict = signal<LayoutEdit | null>(null);
  readonly editingBlocked = computed(() => this.busy() || !!this.conflict() || !!this.pendingColumn());
  readonly canReapply = computed(() => {
    const edit = this.conflict();
    const layout = this.layout();
    return !!(layout && this.page() && edit && applyEdit(layout.columns, edit));
  });
  readonly error = signal('');
  readonly range = signal<Range>({});
  readonly pageIndex = signal(0);

  readonly libraryIds = signal<string[]>([]);
  readonly statuses = signal(new Map<string, SeriesStatus>());
  readonly pollError = signal(false);
  readonly hasUpdates = computed(() => this.page()?.columns.some(column => {
    const current = this.statuses().get(column.seriesId)?.currentVersionId ?? column.currentVersionId;
    return column.selection === 'FollowCurrent' && current && column.resolvedVersionId !== current;
  }));
  private readonly saves = signal(0);

  constructor() {
    // Each new window, library page or publication request supersedes the previous poll.
    // Only the status map changes during polling, never the displayed snapshot.
    effect(onCleanup => {
      const columns = this.page()?.columns ?? [];
      const ids = [...new Set([...this.libraryIds(), ...columns.map(c => c.seriesId)])];
      this.saves();
      this.pollError.set(false);
      if (!ids.length) return;

      const batches = [];
      for (let i = 0; i < ids.length; i += 100) {
        const params = { ids: ids.slice(i, i + 100).join(',') };
        batches.push(this.http.get<SeriesStatus[]>(API + '/series/statuses', { params }));
      }
      let interval = 0;
      const poll = forkJoin(batches).pipe(
        catchError(() => of(null)),
        repeat({ delay: () => timer(interval) })
      ).subscribe(result => {
        this.pollError.set(!result);
        interval = 10000;
        if (!result) return;
        const statuses = result.flat();
        this.statuses.set(new Map(statuses.map(s => [s.seriesId, s])));
        if (statuses.some(s => s.freshness === 'Recalculating')) interval = 1000;
      });
      onCleanup(() => poll.unsubscribe());
    });
  }

  pollNow() {
    this.saves.update(count => count + 1);
  }

  async formulaSaved(saved: SeriesStatus, newName?: string) {
    this.statuses.update(current => new Map(current).set(saved.seriesId, saved));
    this.pollNow();
    if (!newName) return;
    this.pendingColumn.set({ ...saved, displayName: newName });
    await this.add(saved.seriesId);
  }

  async retryColumn() {
    const pending = this.pendingColumn();
    if (!pending || this.busy()) return;
    // A lost PUT response might hide a successful add. Re-read before retrying.
    await this.refresh();
    if (!this.error() && this.pendingColumn()) await this.add(pending.seriesId);
  }

  async refresh() {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      const [sheet] = await firstValueFrom(this.http.get<Sheet[]>(API + '/sheets'));
      await this.load(sheet.id);
    } catch (error) {
      this.error.set(diagnostic(error));
    } finally {
      this.busy.set(false);
    }
  }

  private async load(id: string) {
    const response = await firstValueFrom(this.http.get<Sheet>(API + '/sheets/' + id, { observe: 'response' }));
    await this.accept(response);
  }

  private async accept(response: HttpResponse<Sheet>) {
    this.etag = response.headers.get('ETag')!;
    this.layout.set(response.body);
    const pending = this.pendingColumn();
    if (pending && response.body!.columns.some(c => c.seriesId === pending.seriesId)) {
      this.pendingColumn.set(null);
    }
    this.page.set(null);
    await this.requestPage(0);
  }

  add(seriesId: string) {
    const column: Column = { id: crypto.randomUUID(), seriesId, selection: 'FollowCurrent' };
    return this.save({ kind: 'add', column });
  }

  change(index: number, moveBy: -1 | 1 | 'remove') {
    const column = this.layout()!.columns[index];
    return this.save(moveBy === 'remove' ? { kind: 'remove', column } : { kind: 'move', offset: moveBy, column });
  }

  select(id: string, version: string | null) {
    const column = this.layout()!.columns.find(c => c.id === id)!;
    return this.save({
      kind: 'select',
      column: { ...column, selection: version ? 'Pinned' : 'FollowCurrent', pinnedVersionId: version }
    });
  }

  async save(edit: LayoutEdit) {
    if (this.busy()) return;
    const sheet = this.layout()!;
    const columns = applyEdit(sheet.columns, edit);
    if (!columns) {
      this.error.set('This change no longer applies to the saved layout.');
      return;
    }
    this.busy.set(true);
    this.error.set('');
    try {
      const response = await firstValueFrom(this.http.put<Sheet>(
        API + '/sheets/' + sheet.id, { ...sheet, columns },
        { observe: 'response', headers: { 'If-Match': this.etag } }
      ));
      this.conflict.set(null);
      await this.accept(response);
    } catch (error) {
      if (error instanceof HttpErrorResponse && error.status === 412) {
        // A newly created formula has its own recovery action that checks for a lost acknowledgment.
        if (!this.pendingColumn()) this.conflict.set(edit);
        this.page.set(null);
        try {
          await this.load(sheet.id);
        } catch (reloadError) {
          this.error.set(diagnostic(reloadError));
        }
      } else {
        this.error.set(diagnostic(error));
      }
    } finally {
      this.busy.set(false);
    }
  }

  async navigate(index: number, range?: Range) {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      // The first page has no incoming cursor. Re-fetching it on Back would
      // resolve a new snapshot, possibly with different columns or versions.
      if (index === 0 && !range && this.firstPage) {
        this.pageIndex.set(0);
        this.page.set(this.firstPage);
      } else {
        await this.requestPage(index, range);
      }
    } catch (error) {
      this.error.set(error instanceof HttpErrorResponse && error.status === 410
        ? 'This snapshot expired. Refresh the sheet to start a new window.'
        : diagnostic(error));
    } finally {
      this.busy.set(false);
    }
  }

  private async requestPage(index: number, range = this.range()) {
    const params: Record<string, string> = { ...range };
    if (index > 0) params['cursor'] = this.cursors[index - 1];
    const page = await firstValueFrom(this.http.get<SheetWindow>(
      API + '/sheets/' + this.layout()!.id + '/window', { params }
    ));
    if (index === 0) {
      const expected = this.layout()!.columns;
      if (expected.length !== page.columns.length ||
          expected.some((column, i) => {
            const actual = page.columns[i];
            return column.id !== actual.id || column.seriesId !== actual.seriesId ||
              column.selection !== actual.selection ||
              (column.pinnedVersionId ?? null) !== (actual.pinnedVersionId ?? null);
          })) {
        this.error.set('The sheet changed elsewhere. Refresh to see the saved layout.');
        return;
      }
      this.firstPage = page;
      // Discard older poll results before presenting the new snapshot.
      this.statuses.update(current => {
        const next = new Map(current);
        for (const column of page.columns) next.delete(column.seriesId);
        return next;
      });
    }
    this.cursors.length = index;
    if (page.nextCursor) this.cursors.push(page.nextCursor);
    this.pageIndex.set(index);
    this.range.set(range);
    this.page.set(page);
  }
}
