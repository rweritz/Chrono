import { Component, inject, viewChild, ElementRef, ViewContainerRef } from '@angular/core';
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

@Component({
  selector: 'chrono-app',
  imports: [FormsModule, Icon, Library, MatButtonModule, MatDialogModule, MatMenuModule, MatTooltip],
  providers: [SheetStore],
  templateUrl: './workbench.html'
})
export class Workbench {
  readonly originDialog = OriginDialog;
  private readonly viewContainerRef = inject(ViewContainerRef);
  readonly dialog = inject(MatDialog);
  private readonly toast = inject(MatSnackBar);
  private readonly library = viewChild.required(Library);
  private readonly viewport = viewChild<ElementRef<HTMLElement>>('viewport');
  readonly sheet = inject(SheetStore);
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

  importCsv(seriesId?: string) {
    this.dialog.open(ImportDialog, { data: seriesId ?? null, width: '580px', maxWidth: '96vw' })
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

  dates() {
    this.sheet.navigate(0, {
      ...(this.from && { from: this.from + 'T00:00:00Z' }),
      ...(this.to && { to: this.to + 'T00:00:00Z' })
    });
  }
}
