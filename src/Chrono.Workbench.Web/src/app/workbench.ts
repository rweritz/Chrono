import { Component, inject, viewChild, ElementRef } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogModule } from '@angular/material/dialog';
import { MatMenuModule } from '@angular/material/menu';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltip } from '@angular/material/tooltip';
import { Icon } from './icon';
import { ImportDialog } from './import-dialog';
import { Library } from './library';
import { SheetStore } from './sheet-store';

@Component({
  selector: 'chrono-app',
  imports: [FormsModule, Icon, Library, MatButtonModule, MatDialogModule, MatMenuModule, MatTooltip],
  providers: [SheetStore],
  templateUrl: './workbench.html'
})
export class Workbench {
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

  importCsv() {
    this.dialog.open(ImportDialog, { width: '540px', maxWidth: '96vw' })
      .afterClosed().subscribe((name?: string) => {
        if (!name) return;
        this.library().search(name);
        this.toast.open(name + ' added to your library', 'Dismiss', { duration: 4000 });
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
