import { HttpClient, HttpErrorResponse, HttpResponse } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal } from '@angular/core';
import { catchError, firstValueFrom, of, repeat, timer } from 'rxjs';
import { API, Column, Series, SeriesStatus, Sheet, SheetWindow, diagnostic, readStatuses } from './api';

export interface Range {
  from?: string;
  to?: string;
  rollup?: string;
  period?: string;
}

export const blockSize = 200;

// A chain owns exactly one immutable set of versions. Block zero has no
// incoming cursor, so keep it even after the grid evicts it from its cache.
class Snapshot {
  private readonly cursors: string[] = [];

  constructor(readonly first: SheetWindow, private readonly fetch: (cursor: string) => Promise<SheetWindow>) {
    if (first.nextCursor) this.cursors.push(first.nextCursor);
  }

  async block(index: number, active: () => boolean) {
    if (!index) return this.first;
    // Grid scrolls may skip over a block. Only cursor boundaries survive
    // eviction. Backscrolls must never truncate the forward chain.
    for (let i = Math.min(index, this.cursors.length); i <= index && active(); i++) {
      const cursor = this.cursors[i - 1];
      if (!cursor) return null;
      const result = await this.fetch(cursor);
      if (!active()) return null;
      if (result.nextCursor) this.cursors[i] = result.nextCursor;
      if (i === index) return result;
    }
    return null;
  }
}

type LayoutEdit =
  | { kind: 'rename'; title: string }
  | { kind: 'add' | 'move'; column: Column; before?: string }
  | { kind: 'remove'; column: Column }
  | { kind: 'select'; column: Column };

// Replay by stable IDs, including the destination. A moved column may
// have been pinned in another tab, so always move the saved copy.
function applyEdit(sheet: Sheet, edit: LayoutEdit): Sheet | null {
  if (edit.kind === 'rename') return { ...sheet, title: edit.title };
  const columns = [...sheet.columns];
  const index = columns.findIndex(c => c.id === edit.column.id);
  if (edit.kind !== 'add' && (index < 0 || columns[index].seriesId !== edit.column.seriesId)) return null;
  if (edit.kind === 'select') {
    columns[index] = edit.column;
  } else if (edit.kind === 'remove') {
    columns.splice(index, 1);
  } else {
    if (edit.kind === 'add' && index >= 0) return null;
    const column = edit.kind === 'move' ? columns.splice(index, 1)[0] : edit.column;
    const target = edit.before ? columns.findIndex(c => c.id === edit.before) : columns.length;
    if (target < 0) return null;
    columns.splice(target, 0, column);
  }
  return { ...sheet, columns };
}

// One request chain at a time. Only display acknowledged layouts, never speculative edits.
@Injectable()
export class SheetStore {
  private readonly http = inject(HttpClient);
  private etag = '';
  private snapshot?: Snapshot;
  readonly sheets = signal<Pick<Sheet, 'id' | 'title'>[]>([]);
  readonly expired = signal(false);

  readonly layout = signal<Sheet | null>(null);
  readonly page = signal<SheetWindow | null>(null);
  readonly busy = signal(false);
  readonly pendingColumn = signal<(SeriesStatus & { displayName: string }) | null>(null);
  readonly conflict = signal<LayoutEdit | null>(null);
  readonly editingBlocked = computed(() => this.busy() || !!this.conflict() || !!this.pendingColumn());
  readonly canReapply = computed(() => {
    const edit = this.conflict();
    const layout = this.layout();
    return !!(layout && this.page() && edit && applyEdit(layout, edit));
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

      let interval = 0;
      const poll = readStatuses(this.http, ids).pipe(
        catchError(() => of(null)),
        repeat({ delay: () => timer(interval) })
      ).subscribe(statuses => {
        this.pollError.set(!statuses);
        interval = 10000;
        if (!statuses) return;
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

  async refresh(id = this.layout()?.id ?? localStorage.getItem('chrono.sheet')) {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      const sheets = await firstValueFrom(this.http.get<Pick<Sheet, 'id' | 'title'>[]>(API + '/sheets'));
      this.sheets.set(sheets);
      const selected = sheets.find(item => item.id === id) ?? sheets[0];
      if (selected) {
        await this.load(selected.id);
      } else {
        this.reset();
      }
    } catch (error) {
      this.error.set(diagnostic(error));
    } finally {
      this.busy.set(false);
    }
  }

  private reset() {
    this.snapshot = undefined;
    this.layout.set(null);
    this.page.set(null);
    this.range.set({});
    this.conflict.set(null);
    this.pendingColumn.set(null);
    this.expired.set(false);
    localStorage.removeItem('chrono.sheet');
  }

  async create(title: string) {
    if (this.editingBlocked()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      const response = await firstValueFrom(this.http.post<Sheet>(API + '/sheets', { title }, { observe: 'response' }));
      await this.accept(response);
    } catch (error) {
      this.error.set(diagnostic(error));
    } finally {
      this.busy.set(false);
    }
  }

  async deleteSheet() {
    if (this.editingBlocked()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      await firstValueFrom(this.http.delete(API + '/sheets/' + this.layout()!.id,
        { headers: { 'If-Match': this.etag } }));
      this.reset();
    } catch (error) {
      this.error.set(diagnostic(error));
    } finally {
      this.busy.set(false);
    }
    if (!this.error()) await this.refresh();
  }

  // Update labels without resolving Follow Current or abandoning the cursor.
  metadata(series: Series) {
    this.page.update(page => page && ({
      ...page,
      columns: page.columns.map(c => c.seriesId === series.id
        ? { ...c, displayName: series.displayName, archived: series.archived } : c)
    }));
  }

  private async load(id: string) {
    const response = await firstValueFrom(this.http.get<Sheet>(API + '/sheets/' + id, { observe: 'response' }));
    await this.accept(response);
  }

  private async accept(response: HttpResponse<Sheet>) {
    const sheet = response.body!;
    if (sheet.id !== this.layout()?.id) this.reset();
    localStorage.setItem('chrono.sheet', sheet.id);
    this.etag = response.headers.get('ETag')!;
    this.layout.set(sheet);
    this.sheets.update(list => list.some(s => s.id === sheet.id)
      ? list.map(s => s.id === sheet.id ? sheet : s)
      : [...list, sheet]);
    const pending = this.pendingColumn();
    if (pending && sheet.columns.some(c => c.seriesId === pending.seriesId)) this.pendingColumn.set(null);
    this.page.set(null);
    this.snapshot = undefined;
    try {
      await this.start(this.range());
    } catch (error) {
      // Adding a series may invalidate a temporary roll-up. Keep the
      // acknowledged layout usable and explain why it now shows raw data.
      if (!this.range().rollup || !(error instanceof HttpErrorResponse && error.status === 422)) throw error;
      const { from, to } = this.range();
      await this.start({ ...(from && { from }), ...(to && { to }) });
      this.error.set(diagnostic(error) + ' Showing raw values.');
    }
  }

  add(seriesId: string, before?: string) {
    const column: Column = { id: crypto.randomUUID(), seriesId, selection: 'FollowCurrent' };
    return this.save({ kind: 'add', column, before });
  }

  move(id: string, target: number) {
    const columns = this.layout()!.columns;
    const column = columns.find(c => c.id === id)!;
    const before = columns.filter(c => c.id !== id)[target]?.id;
    return this.save({ kind: 'move', column, before });
  }

  remove(id: string) {
    const column = this.layout()!.columns.find(c => c.id === id)!;
    return this.save({ kind: 'remove', column });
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
    const updated = applyEdit(sheet, edit);
    if (!updated) {
      this.error.set('This change no longer applies to the saved layout.');
      return;
    }
    this.busy.set(true);
    this.error.set('');
    try {
      const response = await firstValueFrom(this.http.put<Sheet>(
        API + '/sheets/' + sheet.id, updated,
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
      if (range) {
        await this.start(range);
      } else {
        const page = await this.block(index);
        if (!page) return;
        this.pageIndex.set(index);
        this.page.set({ ...page, columns: this.page()!.columns });
      }
    } catch (error) {
      this.error.set(diagnostic(error));
    } finally {
      this.busy.set(false);
    }
  }

  async block(index: number, mounted = () => true) {
    const snapshot = this.snapshot;
    const active = () => mounted() && snapshot === this.snapshot;
    if (!snapshot || this.expired()) return null;
    try {
      const result = await snapshot.block(index, active);
      return active() ? result : null;
    } catch (error) {
      if (active()) {
        this.expired.set(error instanceof HttpErrorResponse && error.status === 410);
        this.error.set(this.expired() ? 'This snapshot expired.' : diagnostic(error));
      }
      return null;
    }
  }

  private async start(range: Range) {
    const sheet = this.layout()!;
    const fetch = (cursor?: string) => firstValueFrom(this.http.get<SheetWindow>(
      API + '/sheets/' + sheet.id + '/window',
      { params: { ...range, limit: blockSize, ...(cursor && { cursor }) } }
    ));
    const page = await fetch();
    if (sheet.columns.length !== page.columns.length ||
        sheet.columns.some((column, i) => {
          const actual = page.columns[i];
          return column.id !== actual.id || column.seriesId !== actual.seriesId ||
            column.selection !== actual.selection ||
            (column.pinnedVersionId ?? null) !== (actual.pinnedVersionId ?? null);
        })) {
      this.error.set('The sheet changed elsewhere. Refresh to see the saved layout.');
      return;
    }
    this.error.set('');
    this.snapshot = new Snapshot(page, fetch);
    this.expired.set(false);
    // Discard older poll results before presenting the new snapshot.
    this.statuses.update(current => {
      const next = new Map(current);
      for (const column of page.columns) next.delete(column.seriesId);
      return next;
    });
    this.pageIndex.set(0);
    this.range.set(range);
    this.page.set(page);
  }
}
