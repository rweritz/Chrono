import { CdkDragDrop, CdkDropList } from '@angular/cdk/drag-drop';
import { NgTemplateOutlet } from '@angular/common';
import { Component, inject, signal, viewChild, ElementRef, ViewContainerRef } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogModule } from '@angular/material/dialog';
import { MatMenuModule } from '@angular/material/menu';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltip } from '@angular/material/tooltip';
import { FormulaDialog, FormulaResult } from './formula-dialog';
import { OriginDialog } from './origin-dialog';
import { Icon } from './icon';
import { ImportDialog, ImportResult } from './import-dialog';
import { WindowColumn } from './api';
import { VersionDialog } from './version-list';
import { Library } from './library';
import { SheetStore } from './sheet-store';
import { SheetGrid } from './sheet-grid';
import { StatusComponent } from './status';

@Component({
  selector: 'chrono-app',
  imports: [CdkDropList, NgTemplateOutlet, SheetGrid, StatusComponent, FormsModule, Icon, Library, MatButtonModule, MatDialogModule, MatMenuModule, MatTooltip],
  providers: [SheetStore],
  templateUrl: './workbench.html'
})
export class Workbench {
  readonly dark = signal(document.documentElement.dataset['theme'] === 'dark');

  toggleTheme() {
    this.dark.update(value => !value);
    const theme = this.dark() ? 'dark' : 'light';
    document.documentElement.dataset['theme'] = theme;
    localStorage.setItem('chrono.theme', theme);
  }

  readonly originDialog = OriginDialog;
  private readonly viewContainerRef = inject(ViewContainerRef);
  readonly dialog = inject(MatDialog);
  private readonly toast = inject(MatSnackBar);
  private readonly library = viewChild.required(Library);
  private readonly viewport = viewChild<ElementRef<HTMLElement>>('viewport');
  readonly sheet = inject(SheetStore);
  private readonly container = viewChild.required<ElementRef<HTMLElement>>('container');
  readonly marker = signal<number | null>(null);
  readonly grid = signal(false);
  readonly operations = ['sum', 'average', 'min', 'max', 'count'];
  readonly targets = ['15m', '30m', '1h', '12h', '1d', '1w', '1mo', '3mo', '6mo', '1y'];
  operation = 'sum';
  period = '1d';
  title = '';
  from = '';
  to = '';

  constructor() {
    this.sheet.refresh();
  }

  formula(seriesId?: string, displayName?: string) {
    this.dialog.open(FormulaDialog, {
      viewContainerRef: this.viewContainerRef, width: '960px', maxWidth: '96vw',
      data: seriesId ? { seriesId, displayName } : null
    }).afterClosed().subscribe((result?: FormulaResult) => {
      if (!result) return;
      const { saved, newName } = result;
      this.sheet.formulaSaved(saved, newName);
      if (newName) this.library().search(newName);
      this.toast.open(saved.outcome === 'NoChange' ? 'No change to the saved formula' : 'Formula saved',
        'Dismiss', { duration: 3000 });
    });
  }

  openSource(seriesId?: string, manual = false) {
    this.dialog.open(ImportDialog, { data: { seriesId, manual }, width: '580px', maxWidth: '96vw' })
      .afterClosed().subscribe((result?: ImportResult) => {
        if (!result) return;
        if (!seriesId) this.library().search(result.displayName);
        this.sheet.pollNow();
        const message = seriesId
          ? (result.noChange ? 'No change to the source' : 'Published a new version of ' + result.displayName)
          : result.displayName + ' added to your library';
        this.toast.open(message, 'Dismiss', { duration: 4000 });
      });
  }

  chooseVersion(column: WindowColumn) {
    this.dialog.open(VersionDialog, { data: column, width: '600px', maxWidth: '96vw' })
      .afterClosed().subscribe((version?: string | null) => {
        if (version !== undefined) this.sheet.select(column.id, version);
      });
  }

  async turn(offset: number) {
    await this.sheet.navigate(this.sheet.pageIndex() + offset);
    this.viewport()?.nativeElement.scrollTo({ top: 0 });
  }

  // Use the nearest visible header edge in either view. Grid columns
  // outside its horizontal viewport need not be mounted.
  position(x: number | null) {
    const element = this.container().nativeElement;
    const bounds = element.getBoundingClientRect();
    this.marker.set(null);
    if (x == null || x < bounds.left || x > bounds.right) return;
    const columns = this.sheet.layout()?.columns ?? [];
    const headers = element.querySelectorAll<HTMLElement>('th[data-column-id], .ag-header-cell[col-id]');
    let best = Infinity;
    let before: string | undefined;
    for (const header of headers) {
      const id = header.dataset['columnId'] ?? header.getAttribute('col-id');
      const index = columns.findIndex(c => c.id === id);
      if (index < 0) continue;
      const rect = header.getBoundingClientRect();
      for (const [offset, edge] of [rect.left, rect.right].entries()) {
        const distance = Math.abs(x - edge);
        if (distance >= best || edge < bounds.left || edge > bounds.right) continue;
        best = distance;
        before = columns[index + offset]?.id;
        this.marker.set(edge - bounds.left);
      }
    }
    return before;
  }

  drop(event: CdkDragDrop<unknown>) {
    if (event.isPointerOverContainer && !this.sheet.editingBlocked()) {
      this.sheet.add(event.item.data, this.position(event.dropPoint.x));
    }
    this.marker.set(null);
  }

  rollup(raw = false) {
    const { from, to } = this.sheet.range();
    this.sheet.navigate(0, {
      ...(from && { from }), ...(to && { to }),
      ...(!raw && { rollup: this.operation, period: this.period })
    });
  }

  dates() {
    const { rollup, period } = this.sheet.range();
    this.sheet.navigate(0, {
      ...(rollup && { rollup, period }),
      ...(this.from && { from: this.from + 'T00:00:00Z' }),
      ...(this.to && { to: this.to + 'T00:00:00Z' })
    });
  }
}
