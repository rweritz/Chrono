import { CdkDrag, CdkDragPreview, CdkDropList } from '@angular/cdk/drag-drop';
import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, ViewContainerRef, effect, inject, input, output, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatMenuModule } from '@angular/material/menu';
import { firstValueFrom } from 'rxjs';
import { API, LibraryPage, Series, diagnostic, periods } from './api';
import { Icon } from './icon';
import { SeriesDialog } from './series-dialog';
import { SheetStore } from './sheet-store';
import { StatusDialog } from './status';

@Component({
  selector: 'wb-library',
  imports: [CdkDrag, CdkDragPreview, CdkDropList, MatButtonModule, MatMenuModule, Icon],
  template: `
    <h2><wb-icon name="stack"/>{{ picker() ? 'Insert a series' : 'Series library' }}</h2>
    <div class="search">
      <wb-icon name="search"/>
      <input type="search" placeholder="Search series" aria-label="Search series"
             [value]="query()" (input)="search($event.target.value)">
    </div>
    @if (!picker()) {
      <label class="archived">
        <input type="checkbox" [checked]="archived" (change)="archived = $event.target.checked; search(query())">
        Include archived
      </label>
    }
    <div class="results" cdkDropList [cdkDropListSortingDisabled]="true"
         [cdkDropListConnectedTo]="picker() ? [] : ['sheet-drop']">
      @for (series of page()?.items; track series.id) {
        <div class="library-item" cdkDrag [cdkDragData]="series.id"
             [cdkDragDisabled]="picker() || sheet.editingBlocked() || !sheet.layout()"
             [cdkDragStartDelay]="{ mouse: 0, touch: 250 }"
             (cdkDragMoved)="drag.emit($event.pointerPosition.x)" (cdkDragEnded)="drag.emit(null)">
          <div class="drag-name" *cdkDragPreview>{{ series.displayName }}</div>
          <button type="button" class="series" [disabled]="!picker() && (sheet.editingBlocked() || !sheet.layout())"
                  [attr.aria-label]="picker() ? 'Insert ' + series.displayName : 'Add ' + series.displayName + ' to sheet'"
                  (click)="picker() ? insert.emit(series.formulaName) : sheet.add(series.id)">
            <wb-icon [name]="series.kind === 'Derived' ? 'formula' : 'chart'"/>
            <span>
              <strong>{{ series.displayName }}</strong>
              @if (series.archived) { <small>Archived · </small> }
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
            <button type="button" class="icon" [matMenuTriggerFor]="menu"
                    [attr.aria-label]="'Manage ' + series.displayName"><wb-icon name="menu"/></button>
            <mat-menu #menu>
              <button mat-menu-item [disabled]="sheet.editingBlocked() || !sheet.layout()"
                      (click)="manage(series, 'Insert')">Insert at position…</button>
              @if (series.kind === 'Derived') {
                <button mat-menu-item (click)="status(series)">Calculation status</button>
              }
              <button mat-menu-item (click)="manage(series, 'History')">Version history</button>
              @if (!series.archived) {
                <button mat-menu-item (click)="edit.emit(series)">
                  {{ series.kind === 'Derived' ? 'Edit formula' : 'Update source' }}
                </button>
                <button mat-menu-item (click)="manage(series, 'Rename')">Rename series</button>
                <button mat-menu-item (click)="manage(series, 'Archive')">Archive series</button>
              }
            </mat-menu>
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
  private readonly dialog = inject(MatDialog);
  private readonly viewContainerRef = inject(ViewContainerRef);
  readonly drag = output<number | null>();
  archived = false;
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

  manage(series: Series, action: SeriesDialog['action']) {
    this.dialog.open(SeriesDialog, {
      viewContainerRef: this.viewContainerRef, data: { series, action }, width: '540px', maxWidth: '96vw'
    }).afterClosed().subscribe((updated?: Series) => {
      if (updated) this.search(action === 'Rename' ? updated.displayName : this.query());
    });
  }

  status(series: Series) {
    this.dialog.open(StatusDialog, {
      data: { seriesId: series.id, displayName: series.displayName },
      viewContainerRef: this.viewContainerRef, width: '500px', maxWidth: '96vw'
    });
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
      if (this.archived) params['includeArchived'] = 'true';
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
