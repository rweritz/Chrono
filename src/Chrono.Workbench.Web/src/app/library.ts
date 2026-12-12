import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, effect, inject, input, output, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { firstValueFrom } from 'rxjs';
import { API, LibraryPage, Series, diagnostic, periods } from './api';
import { Icon } from './icon';
import { SheetStore } from './sheet-store';

@Component({
  selector: 'wb-library',
  imports: [MatButtonModule, Icon],
  template: `
    <h2><wb-icon name="stack"/>{{ picker() ? 'Insert a series' : 'Series library' }}</h2>
    <div class="search">
      <wb-icon name="search"/>
      <input type="search" placeholder="Search series" aria-label="Search series"
             [value]="query()" (input)="search($event.target.value)">
    </div>
    <div class="results">
      @for (series of page()?.items; track series.id) {
        <div class="library-item">
          <button type="button" class="series" [disabled]="!picker() && (sheet.editingBlocked() || !sheet.layout())"
                  [attr.aria-label]="picker() ? 'Insert ' + series.displayName : 'Add ' + series.displayName + ' to sheet'"
                  (click)="picker() ? insert.emit(series.formulaName) : sheet.add(series.id)">
            <wb-icon [name]="series.kind === 'Derived' ? 'formula' : 'chart'"/>
            <span>
              <strong>{{ series.displayName }}</strong>
              @if (picker()) { <code>{{ series.formulaName }}</code> }
              <small>{{ series.unit }} · {{ periods.get(series.period) }}
                @if (series.kind === 'Derived') {
                  · {{ sheet.statuses().get(series.id)?.freshness ?? series.freshness }}
                }
              </small>
            </span>
            <wb-icon name="add"/>
          </button>
          @if (!picker()) {
            <button type="button" class="icon"
                    [attr.aria-label]="(series.kind === 'Derived' ? 'Edit formula for ' : 'Update source for ') + series.displayName"
                    (click)="edit.emit(series)"><wb-icon name="edit"/></button>
          }
        </div>
      } @empty {
        @if (error()) {
          <p role="alert">{{ error() }}</p>
          <button matButton (click)="search(query())">Retry</button>
        } @else if (busy()) {
          <p role="status">Loading series…</p>
        } @else if (query()) {
          <p role="status">No matching series</p>
          <button matButton (click)="search('')">Clear search</button>
        } @else {
          <p>Your imported series will appear here.</p>
        }
      }
    </div>
    @if (page()?.nextCursor || pageIndex() > 0) {
      <nav aria-label="Library pages">
        <button class="icon" aria-label="Previous series" [disabled]="!pageIndex() || busy()"
                (click)="load(pageIndex() - 1)"><wb-icon name="back"/></button>
        <span>Page {{ pageIndex() + 1 }}</span>
        <button class="icon" aria-label="Next series" [disabled]="!page()?.nextCursor || busy()"
                (click)="load(pageIndex() + 1)"><wb-icon name="next"/></button>
      </nav>
    }
  `
})
export class Library {
  private readonly http = inject(HttpClient);
  readonly picker = input(false);
  readonly insert = output<string>();
  readonly edit = output<Series>();
  readonly sheet = inject(SheetStore);
  readonly periods = periods;
  readonly query = signal('');
  readonly page = signal<LibraryPage | null>(null);
  readonly error = signal('');
  readonly busy = signal(false);
  readonly pageIndex = signal(0);

  private readonly cursors: string[] = [];
  private request = 0;
  private debounce?: ReturnType<typeof setTimeout>;

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.debounce));
    effect(() => {
      if (!this.picker()) {
        this.sheet.libraryIds.set(this.page()?.items.map(s => s.id) ?? []);
      }
    });
    this.search('');
  }

  search(value: string) {
    this.query.set(value);
    this.pageIndex.set(0);
    this.page.set(null);
    this.busy.set(true);
    this.error.set('');
    this.request++;
    clearTimeout(this.debounce);
    this.debounce = setTimeout(() => this.load(0), value ? 200 : 0);
  }

  async load(index: number) {
    const request = ++this.request;
    this.busy.set(true);
    try {
      const params: Record<string, string> = { search: this.query(), limit: '20' };
      if (index) params['cursor'] = this.cursors[index - 1];
      const page = await firstValueFrom(this.http.get<LibraryPage>(API + '/series', { params }));
      if (request !== this.request) return;
      this.cursors.length = index;
      if (page.nextCursor) this.cursors.push(page.nextCursor);
      this.page.set(page);
      this.pageIndex.set(index);
    } catch (error) {
      if (request !== this.request) return;
      this.page.set(null);
      this.error.set(diagnostic(error));
    } finally {
      if (request === this.request) this.busy.set(false);
    }
  }
}
