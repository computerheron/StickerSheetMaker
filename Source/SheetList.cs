using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StickerSheet {
    internal sealed partial class LayoutEditor {
        readonly DataGridView quantities=new DataGridView {
            AccessibleName="Sticker quantities",ReadOnly=true,AllowUserToAddRows=false,
            AllowUserToDeleteRows=false,AllowUserToResizeRows=false,AllowUserToResizeColumns=false,
            RowHeadersVisible=false,MultiSelect=false,ScrollBars=ScrollBars.Vertical,
            BackgroundColor=Color.White,BorderStyle=BorderStyle.None,
            CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal,
            GridColor=Color.FromArgb(220,228,236),EnableHeadersVisualStyles=false,
            ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing
        };
        void BuildSheetList() {
            At(front,frontInfo,"Click a name to select all copies.",0,0,265,27).AutoEllipsis=true;
            At(front,quantities,"",0,31,265,263);
            quantities.ColumnHeadersHeight=28;quantities.RowTemplate.Height=34;
            var header=quantities.ColumnHeadersDefaultCellStyle;
            header.BackColor=Color.FromArgb(234,240,247);header.ForeColor=ForeColor;
            header.Font=bold;header.Alignment=DataGridViewContentAlignment.MiddleCenter;
            var style=quantities.DefaultCellStyle;
            style.SelectionForeColor=style.ForeColor=ForeColor;
            style.SelectionBackColor=style.BackColor=Color.White;
            style.Alignment=DataGridViewContentAlignment.MiddleCenter;
            var name=new DataGridViewTextBoxColumn {Name="Sticker",AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill};
            name.DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleLeft;
            name.DefaultCellStyle.Padding=new Padding(3,0,0,0);
            name.DefaultCellStyle.ForeColor=name.DefaultCellStyle.SelectionForeColor=accent;
            name.HeaderCell.Style.Alignment=DataGridViewContentAlignment.MiddleLeft;
            quantities.Columns.Add(name);
            quantities.Columns.Add(QuantityButton("Subtract","\u2212"));
            quantities.Columns.Add(new DataGridViewTextBoxColumn {Name="Qty",Width=45});
            quantities.Columns.Add(QuantityButton("Add","+"));
            foreach(DataGridViewColumn column in quantities.Columns)column.SortMode=DataGridViewColumnSortMode.NotSortable;
            quantities.CellClick+=delegate(object sender,DataGridViewCellEventArgs e) {
                if(e.RowIndex<0 || e.ColumnIndex<0 || binding || Busy || scene==null)return;
                ChangeQuantity((int)quantities.Rows[e.RowIndex].Tag,e.ColumnIndex==1?-1:e.ColumnIndex==3?1:0);
            };
            quantities.CellMouseEnter+=delegate(object sender,DataGridViewCellEventArgs e) {
                quantities.Cursor=e.RowIndex>=0?Cursors.Hand:Cursors.Default;
            };
            ButtonAt(front,"Restore original positions",0,301,264,RestoreFront,
                "Restore original positions, sizes and angles for the selection or the entire sheet.");
            At(front,new Label(),"Drag a square corner to resize. Use the round handle to rotate the group or right-drag to turn each copy in place.",0,340,265,64);
        }
        static DataGridViewButtonColumn QuantityButton(string name,string text) {
            var column=new DataGridViewButtonColumn {Name=name,HeaderText="",Width=34,
                Text=text,UseColumnTextForButtonValue=true};
            column.DefaultCellStyle.Padding=new Padding(1,2,1,2);
            return column;
        }
        void RefreshSheetList() {
            var groups=Enumerable.Range(0,scene.Count).GroupBy(scene.Design).OrderBy(g=>g.Key).ToArray();
            if(quantities.Rows.Count!=groups.Length)quantities.RowCount=groups.Length;
            for(int k=0;k<groups.Length;k++) {
                var group=groups[k];var row=quantities.Rows[k];
                var source=scene.Sources[group.First()];
                if(!Equals(row.Tag,group.Key) || row.Cells[0].ToolTipText!=source) {
                    row.Tag=group.Key;
                    row.Cells[0].Value=Path.GetFileName(source);row.Cells[0].ToolTipText=source;
                    row.Cells[1].ToolTipText="Remove one copy";
                    row.Cells[2].ToolTipText="Select all matching stickers";
                    row.Cells[3].ToolTipText="Add one copy without moving the others";
                }
                if(!Equals(row.Cells[2].Value,group.Count()))row.Cells[2].Value=group.Count();
                var color=group.Any(selected.Contains)?Color.FromArgb(219,236,255):Color.White;
                row.DefaultCellStyle.SelectionBackColor=row.DefaultCellStyle.BackColor=color;
            }
        }
        async void ChangeQuantity(int design,int direction) {
            try {await ChangeQuantityAsync(design,direction);}
            catch(OperationCanceledException) {}
            catch(Exception e){if(!IsDisposed){note=e.GetBaseException().Message;Notify();}}
            finally{if(!IsDisposed && !Busy)paper.Focus();}
        }
        async Task ChangeQuantityAsync(int design,int direction) {
            if(Busy || back || dragging!=Drag.None)return;
            var rows=Enumerable.Range(0,scene.Count).Where(i=>scene.Design(i)==design).ToArray();
            if(rows.Length==0)return;
            if(direction==0){SelectCopies(rows,Keys.None,false);return;}
            var chosen=rows.Where(selected.Contains).ToArray();
            if(direction<0) {
                int drop=(chosen.Length==0?rows:chosen).Last();
                // Update the grid after its cell-click handler returns.
                await Task.Yield();
                if(IsDisposed || Busy || back || drop>=scene.Count || scene.Design(drop)!=design)return;
                Edit(delegate{
                    scene.RemoveCopies(new System.Collections.Generic.HashSet<int>{drop});
                    selected.Clear();knobVisible=false;
                });
                return;
            }
            int donor=chosen.Length==0?rows[0]:chosen[0];
            SetBusy(true,"Looking for open space on the sheet.");
            try {
                var row=await Task.Run(()=>scene.FindRoom(donor,token),token);
                if(IsDisposed || token.IsCancellationRequested)return;
                Edit(delegate{
                    scene.AddCopy(donor,row);
                    selected.Clear();selected.Add(scene.Count-1);
                });
            } finally {if(!IsDisposed)SetBusy(false,null);}
        }
    }
}
