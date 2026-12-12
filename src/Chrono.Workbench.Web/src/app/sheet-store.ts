import { HttpClient, HttpErrorResponse, HttpResponse } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { API, Column, Sheet, SheetWindow, diagnostic } from './api';

export interface Range {
  from?: string;
  to?: string;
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
  readonly error = signal('');
  readonly range = signal<Range>({});
  readonly pageIndex = signal(0);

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
    this.page.set(null);
    await this.requestPage(0);
  }

  add(seriesId: string) {
    const column: Column = { id: crypto.randomUUID(), seriesId, selection: 'FollowCurrent' };
    return this.save([...this.layout()!.columns, column]);
  }

  change(index: number, moveBy: -1 | 1 | 'remove') {
    const columns = [...this.layout()!.columns];
    const [column] = columns.splice(index, 1);
    if (moveBy !== 'remove') columns.splice(index + moveBy, 0, column);
    return this.save(columns);
  }

  private async save(columns: Column[]) {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    const sheet = this.layout()!;
    try {
      const response = await firstValueFrom(this.http.put<Sheet>(
        API + '/sheets/' + sheet.id, { ...sheet, columns },
        { observe: 'response', headers: { 'If-Match': this.etag } }
      ));
      await this.accept(response);
    } catch (error) {
      if (error instanceof HttpErrorResponse && error.status === 412) {
        try {
          await this.load(sheet.id);
          this.error.set('The sheet changed elsewhere. The saved layout is open. Please reapply your change.');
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
          expected.some((column, i) => column.id !== page.columns[i].id || column.seriesId !== page.columns[i].seriesId)) {
        this.error.set('The sheet changed elsewhere. Refresh to see the saved layout.');
        return;
      }
      this.firstPage = page;
    }
    this.cursors.length = index;
    if (page.nextCursor) this.cursors.push(page.nextCursor);
    this.pageIndex.set(index);
    this.range.set(range);
    this.page.set(page);
  }
}
