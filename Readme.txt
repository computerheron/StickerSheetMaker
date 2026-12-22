STICKER SHEET MAKER  0.9.17  |  STICKER PRINT AND CUT  0.8.4
Windows 10 / 11  |  64-bit  |  Silhouette Studio
Both programs are pre-release builds.

GET STARTED

1. Extract the entire folder somewhere you can save files. Open
   StickerSheetMaker.exe. Keep StickerPrintAndCut.exe, engine and runtime
   beside it. Both programs work offline and include Python.
2. Choose Edge Detection if needed, then drop in PNG, WebP or JPEG
   artwork (.jpg or .jpeg) or click Browse. Select several files for a
   mixed sheet. Use + Add sticker to add another design.
3. Choose Paper and Registration marks in Input / Output. The preview
   shows one sticker and updates as you change settings or release a slider.
4. Click Edit to adjust the outlines. Preview sheet starts with one copy
   per file. Choose Max to fill the page with the selected design or
   Equal Fill to add copies of all designs. Show sticker switches back.
5. Click Save sheet to save the .studio3 project and an optional PNG
   guide. Open in Studio opens the current sheet in Silhouette Studio.
   Print and Cut opens the companion preview without sending a job.

Try the editor with the sample artwork in Examples\Log_off2.png.

EDGE DETECTION

The main window sets Edge Detection and Aggression for incoming files.
To adjust a loaded design, open Edit and choose Sticker. Change the
mode or release the Aggression slider to see the updated artwork and
cut lines. Undo steps back. Apply keeps the changes for all copies of
that design. Your original image file stays untouched.

  None                       Keep the image as supplied. This is the default.
  Remove background          Clear everything outside the sticker edge.
  Remove drop shadow         Clear the shadow and keep the sticker rim.
  Remove drop shadow+border  Clear the shadow and the detected rim.

Aggression starts at 50. Raise it toward 100 to pick up less distinct
edges or remove denser shadows. Lower it toward 0 to keep fine details.
Each pass looks for separate pieces and interior gaps, then smooths the
cut lines using Smoothness. Check the preview for faint edges or very
small openings. Tight gaps may have too little room for both cut lines.

REAR LOGOS AND MANUAL PLACEMENT

Choose Rear Logos next to Preview sheet. Add logo accepts a still PNG,
WebP, JPEG or BMP and trims transparent margins. Choose Add Text for
up to three lines of text, alone or centered below an image. Use Add
Text again to edit or remove the caption. Replacing the image keeps
your text. Choose Edit, then Back to work on selected stickers.

The program finds a large clear area inside each sticker and fits the
whole logo there. Changing the picture or caption resets the group's
position, size and angle. The thin red outlines are preview guides only.

Turn the paper left to right by default. For a top-to-bottom turn, use
Settings > Rear logos and editor > Flip sheet. Apply the change to the
current sheet if needed. Text stays readable. The rear alignment dot
prints in the same physical corner as the front dot for either turn.
Each side has its own dot switch. The dot is never cut.

To set the initial fit, open Settings > Rear logos and editor.
Default Edge Clearance starts at 0.050 in. Negative values allow the
logo to extend beyond the outline. To change the fit for every copy
on the current sheet, select Also apply to this sheet before saving
defaults.

Edit opens on your current view. Choose Sticker, Sheet or Back at the
top. If the editor fits, it opens in the preview pane and the main
window stays large enough for editing. Choose Pop out to detach it.
Smaller windows start with a separate editor. Apply keeps the current
layout. Cancel discards unapplied changes. Edits to sheet
positions and individual backs stay in this session. Export both sides
to keep a printable copy before starting another project.

  Select     Click a sticker, drag from empty space or Ctrl+click to
             toggle copies. Shift+click selects the whole design.
             Ctrl+Shift adds a design. Sheet and Back share a selection.
  Quantity   In Sheet, click a name to select every copy on the page.
             Use + to fit another copy into open space. Select a resized
             copy first to duplicate its size. Use minus to remove one.
  Move       Drag a selection or use arrows on the canvas. Shift+arrow
             nudges ten steps. The mouse wheel zooms and middle-drag pans.
  Resize     Drag a square corner of the dotted box. The opposite corner
             stays in place. Artwork and cuts scale together. A group
             keeps its proportions. The size readout is in inches.
  Rotate     Drag the round handle in Sheet to turn the selection as a
             group. Right-drag turns copies about their own centers.
             The back follows. Apply checks perimeter and sticker gaps.
  Delete     On Sheet, remove the selected copies and their backs.
             On Back, delete the selected logos or blue cut pairs.
             Front stickers stay in place. Reset lines restores removed
             back cuts. Delete with no selection leaves the sheet alone.
  Undo       Use Ctrl+Z or Ctrl+Y to undo or redo layout changes.

Applied manual positions take precedence over automatic filling on
Preview sheet and Print and Cut. Quantity changes, Hard Sort and
changes to sticker dimensions can rearrange the front. Use the Back
view again to check your logos after changing the layout.

In Back, logo and angle controls affect the selection or all copies
when nothing is selected. The Logo size slider runs from 5% to 300%.
The + button can go past 300%. Click the percentage to return to 100%.
Each click of + or minus changes the size by five percentage points.
Moving or rotating a logo keeps its size. Check the red guides for
artwork extending past the sticker edge.

Click a logo to see a green frame. Click a blue cut stroke to highlight
the pair in blue with dots at the ends. Drag or use the arrow keys to
move the selection. The round handle turns the selected logos or line
pairs in place. Use Recenter logos or Reset lines to restore positions.

Turn on Tiling to repeat artwork across each sticker. Smaller logos
give more repeats. Use Angle beside Tiling to turn the pattern. The
single logo and Back cut each keep their own angle. A green outline
shows the whole tiled area. Turn off Tiling to see the single logo.

Regenerate rechecks the back against the current front and keeps your
edits. The message at the bottom reports alignment, manual offsets and
possible bleed. Inspect the red guides and rear cut settings before export.

With a single shared logo, added designs inherit it. When multiple logos
or independent sizes are in use, new copies use their nearest matching
design. An unmatched design starts blank. The front view defers rear
rendering until you view or export the back.

Back cut adds registration marks and two blue strokes per sticker at
thirds across its long dimension. Rotating the strokes adjusts their
length. The ends extend a short distance beyond each edge within the
calibrated cutting area. Check tight arrangements before cutting. Force,
speed and passes here control the back only. Verify settings on scrap.

Export rear writes the layout as a full-size PDF or a Studio project.
The PDF includes printable art and enabled guides. Cut strokes are kept
in the Studio project. Choose Actual size or 100% for the PDF. Keep the
same paper size and orientation on both sides. Check the first pair on
plain paper against a light before using sticker stock.

Save sheet and Print and Cut create a matching name_rear.studio3 when
there is logo art or a back cut. Keep the pair together. In Print and
Cut, click Rear beside the zoom controls and Front to return. Each side
keeps its own zoom, layers and blade settings. A missing or mismatched
pair disables the button. Reopen the front if you add its rear later.

SETTINGS

Settings beside Defaults saves your preferred dimensions, paper,
registration, cut profiles, sheet, editor and rear options between
launches. Use current front copies the controls into the settings
dialog. Save defaults stores them for the next session. Select the
apply option to update the current sheet as well. Factory values
restores the shipped choices in the dialog.

MIXING DESIGNS AND SETTING QUANTITIES

Start with one copy per file, even for a single design. Click Preview
sheet to see the layout. Click the number to set an exact quantity.
With a single design, you can also choose Auto-fill in that dialog to
fill the page automatically as you change settings.

Use + Add sticker to mix artwork. This keeps quantities you set by hand.
Adding the same path again adds another copy. Use the arrows below
Sticker preview to cycle through designs.
Edit works on the selected design and all its copies. Each design keeps
its size, outlines, trim distance, smoothness, edge detection, join width,
cut visibility and saved outline or paint changes.

In Sticker preview, Remove beside Edit takes the selected design and
its copies off a mixed sheet. Your saved edits stay intact.

In Sheet preview, choose a sticker from the dropdown. Use minus and
plus to adjust copies, even while the preview updates. Rapid clicks
are combined. Max fills the available space with the chosen design
while keeping the other quantities and spacing. The number settles on
the count that fits. Edit opens the Sheet view. Hard Sort sits beside
Edit in this view.

Equal Fill beside Max runs Hard Sort on the current copies, then adds
equal numbers of each design. With 2 A and 4 B and room for 4 more,
you get 4 A and 6 B. An odd last spot goes to the less represented
design if it fits. The sheet gap and existing copies are preserved.
Cancel stops the search.

Preview sheet, Save sheet, Open in Studio and Print and Cut keep the
quantities you chose. You can print a partial sheet directly.

Enlarge the window for a larger preview. When the preview moves to the
right of the processing log, both view buttons move below the preview.
Use Preview sheet or Show sticker to change the front view. Use Rear
Logos or Front sheet to switch sides. Narrow the window to return the
buttons to the Save sheet row.

The sheet shares paper, registration, gap, perimeter, alignment dot and
one force, speed and passes profile per line color.

Hard Sort searches many rotations and placement orders for a tighter
arrangement. It keeps the quantities and gap. When a new copy does not
fit quickly, the program tries Hard Sort automatically. If no valid fit
is found, the previous count and positions remain. Cancel stops the
search. A failed search does not rule out every possible arrangement.
The log identifies skipped files when only part of a selection fits.

Sheet Maker uses Rust to trace and fit the inner and outer cut lines,
smooth them, check for narrow returns and arrange copies on the sheet.
It can use up to eight CPU threads. Keep sticker_native.dll in the
engine folder. It also handles layout editing and rear rendering.

To make separate projects, use Folder or hold Shift while clicking
Browse and select several files. These batches still fill a separate
sheet per image. Ordinary Browse replaces the current sheet.

PAPER AND REGISTRATION MARKS

Choose 12 × 12 in (default) or US Letter (8.5 × 11 in, portrait).
Changing Paper recalculates the layout and available space. Sticker size
and saved edits stay the same. If a sticker cannot fit, reduce Overall
size. Choose Max to fill the available space with the selected design.

Registration marks defaults to Auto. Connect the cutter by USB before
generating a sheet, or choose a pattern to prepare files for another
machine. With no cutter connected, Auto uses CAMEO 5 Alpha (5a).

  CAMEO 5 Alpha     Four L-shaped corner marks
  CAMEO 3, 4, 5     A square at upper left and L marks at upper right
                    and lower left
  None              No registration marks in the preview, project or print

None keeps the same packing area, alignment dot and perimeter options.
You can print the sheet. Direct cutting and mark scanning require a
marked sheet. Select a mark style in Sheet Maker and generate a new
sheet before using those commands.

For marked projects, the Studio file saves the pattern. Print and Cut uses its
own selected cutter to choose the marks for preview, printing and cutting.
If you change cutters, check the preview again. Reprint if the pattern
has changed. The app cannot change the marks on a sheet already printed.

DIMENSIONS AND CUT LINES

Overall size   2.5 in     Longest side of the finished sticker
Inner outline  0.030 in   From the artwork to the red inner cut
Outer outline  0.025 in   From the red cut to the blue outer cut
Smoothness     100        Maximum smoothing

Enter distances in decimal inches. Overall size changes by 0.1 in from
0.5 to 11 in. Each outline changes by 0.005 in from 0.005 to 0.250 in.
Both offsets count toward the size before rotation. With the default
offsets, a 2.5 in rectangular sticker has about 2.390 in of artwork.
Increasing either offset reduces the artwork proportionally to keep
the size fixed.

Move Smoothness toward 0 to follow finer detail or toward 100 to soften
small bumps and bends. The factory default is 100. If you previously
saved a different default, the program keeps it.

Four independent checkboxes start on. Their settings apply to the preview
and the saved project.

  Red · Cut 1       Inner cut around each sticker
  Blue · Cut 2      Outer cut around each sticker
  Cut perimeter     Red kiss cut around the entire sheet
  Alignment dot     Small red dot for printing only

Use Sheet settings to switch the perimeter and dot on or off. For example,
turn off Red and leave Cut perimeter on to keep just the sheet's red cut.
The red force, speed and passes apply to all enabled red paths.

Both outline offsets count toward sticker size even when a cut is off.
Turning off Cut perimeter keeps the same page limits. Turning off Alignment
dot frees up the space reserved for the dot. The calibrated registration
marks stay in place either way. Use Preview sheet to see these changes.

DRAG THE LINES

Click Edit and choose Drag. Zoom with the wheel, pan by dragging with the
right mouse button and click Fit to see the entire sticker.

On a mixed sheet, use Working sticker in the editor to change designs.
If you have unsaved changes, Yes applies them to the current sticker,
No discards them and Cancel keeps the current sticker open. Changes
already applied to another design stay saved.

To keep a consistent border, enable both cuts and leave both lines
unlocked. Grab the red inner cut with the left mouse button. Blue follows
red as you drag. Release to rebuild the blue outline at the current
Outer outline spacing, 0.025 in by default. If you just changed that
setting in the editor, click Redraw first to use the new spacing.

Dragging blue moves both unlocked curves together. Check Lock blue to
adjust only red, or Lock red to adjust only blue. Radius sets how far a
pull reaches, in inches. Use a small radius for a corner or a larger one
for a gentle bend. You can pull cuts into the artwork. Ink beyond the cut
still prints, so check for bleed near other stickers. The editor can
spread or shorten a pull to preserve cut spacing. It checks the curves again
on release. In tight bends it can merge sections of the same line that
come within the Trim distance under Sheet settings. The default is
0.025 in. Set it from 0.000 to 0.100 in in steps of 0.001 in. Zero
turns off this trimming. Sheet gap still applies between stickers.

BRUSHES FOR CUTS AND ARTWORK

1. Choose Include to add material to the sticker. Start inside the main
   shape and paint outward, or paint over a hole to fill it.
2. Choose Exclude to remove material. Paint across an edge to make a
   notch. For a freeform hole, keep the entire brush inside the sticker
   and paint the area you want removed. You can cut through printed
   details. The original image and printed artwork stay unchanged.
3. Choose Erase to remove parts of the printed image. Drag over a detail
   to make it transparent on every copy. The cut lines stay in place.
   The original image file stays intact.
4. Set Brush size with the slider or number box. The diameter starts at
   0.200 in and changes in steps of 0.010 in. The maximum is 20% of the
   sticker's width. A sticker 2.5 in wide allows up to 0.500 in. On
   narrow stickers the maximum also limits the starting diameter and
   can reduce the usual minimum of 0.050 in.
5. Release the mouse to apply each stroke. Include and Exclude reshape
   both outlines, even when you have locked one or both for dragging.
   Press Ctrl+Z to undo one stroke or Ctrl+Y to restore it.

Check both colors around holes. A small hole may have room for only a
red cut. Enlarge it if you need a blue cut too. You can narrow a join
as long as the sticker stays connected. If a stroke would split the
sticker, shorten it or try a smaller brush.

REDRAW, SMOOTH AND SAVE

Choose Smooth to soften a section of an unlocked cut line. Set Brush
size and Smoothness, then drag over the line and release. Pending
spacing changes apply first. Ctrl+Z undoes the stroke.

Choose Redraw to refit the sections of the lines you dragged.
It also applies any changes to Inner outline and Outer outline across
the sticker. Leave the spacing unchanged to keep the update local.

Choose Smooth all to use the Smoothness slider on the entire sticker,
including the edges of interior holes. Smooth all applies pending
outline spacing, too. Inspect narrow joins and bends after smoothing.

Undo (Ctrl+Z) and Redo (Ctrl+Y) step through changes. Apply or X saves
the artwork edits and curves and returns the applied settings to the
main window. Cancel discards changes made since opening the editor.

Each active Edge Detection mode and aggression level keeps separate
edits for the same image.
Saved edits follow the artwork across copies, size changes, outline
offsets and smoothness settings. Check the result in Preview sheet. After
a sheet has been drawn, Edit also lets you inspect it at a larger size.

DEFAULTS AND RELOAD

Both buttons ask for confirmation. No is selected initially and leaves
everything as it is.

Defaults resets the settings and keeps your edits and file paths.
On a mixed sheet, Defaults and Reload affect the selected design only.
The sheet settings and output path stay in place.

For a single design, Reload discards saved and current edits, resets
the dimensions and output path, and reads the image from disk. Both
Defaults and Reload keep the design's current edge settings.
In a batch with no preview, Reload affects only the first image. Your
source file and previously generated sheets stay intact.

To clear edits while keeping your settings, use Reset in the editor
and click Apply.

The app stores adjustments in the Edits folder beside StickerSheetMaker.exe.
The original image stays untouched. Reopening the same image restores your
edits. Renaming, moving or modifying the image can give it a new identity.
Keep Edits when upgrading. If the app cannot write there, the log warns
that changes will only last until you close the program.

PREVIEWS AND LAYOUT

Preview sheet shows the number of copies actually placed.

The single sticker preview skips page layout and file creation. The bottom
log shows elapsed time in milliseconds. Repeated previews can reuse a
drawing. Sheet gap, perimeter, dot and machine settings leave the single
sticker's shape unchanged. A batch preview uses the first image. To adjust
each design, open it individually and save its edits before the batch.

Join width starts at 0.180 in. Unprinted material joins separate details
so they peel as one sticker. This setting applies to automatic outlines.
You can narrow a join in Edit without changing the setting. The contours
can widen near tight returns or detached parts. The generator uses the
selected trim distance and drops small unsafe internal loops. Inspect
intricate designs in Edit.

Sheet gap starts at 0.050 in between outer contours and from each outer
contour to the sheet boundary. The generator compares rotated and
staggered arrangements. The log reports size, copy count and resolution.
The sheet preview and PNG guide show registration marks when enabled.

SAVE AND OPEN A SHEET

Save sheet writes one project for a mixed sheet. It can reuse
the preview layout when the image and settings still match.
A single project goes beside its input by default. A batch goes into a
Sticker Sheets folder. Change the destination with the output Browse button.
Existing files are preserved with numbered names for new projects. Cancel
stops the active job and keeps projects already saved. Folder scans skip
files ending in -Preview.png. Open last opens the most recently saved
project. Open folder shows its location.

Open in Studio opens the current sheet in Silhouette Studio. In a batch,
it opens the previewed image only. Print and Cut opens all selected
sheets in the companion. Both buttons build and save any sheets they
need. They reuse an unchanged project saved during this session when
the artwork, settings and destination still match.

STICKER PRINT AND CUT  0.8.4

Use + or Ctrl+O to open a .studio3 project, or drop it into the window.
Select the connected cutter before printing. Check the size on the active
tab and the mark count beside the cutter. With no cutter, the preview
and print default to the four marks for CAMEO 5 Alpha on marked sheets.
Sheets made with None stay unmarked regardless of the selected cutter.

Sheet Maker projects have five checkboxes below the preview.

  Alignment dot        Show and print the red dot if the sheet has one.
  Registration marks   Show and print the registration marks.
  Art                  Show or hide the artwork in this tab's preview.
  Red cuts             Show red paths and enable red cutting.
  Blue cuts            Show blue paths and enable blue cutting.

Hiding Art lets you inspect the cut lines against white. Sheet Maker
artwork still prints. Turn Art on and both cut colors off to see the print
layer. The alignment dot and registration marks can be turned off
independently. These choices affect the tab only. They never change the
saved .studio3 file or its settings in Silhouette Studio.

Choose Print settings or press Ctrl+P for the Windows print dialog.
Set the printer, copies, paper size, orientation and print quality.

  Print   Save the settings and print the active sheet immediately.
          There is no second confirmation.
  Apply   Save the settings and close the dialog without printing.
  Cancel  Keep the previously saved settings and close without printing.

Print and Cut remembers printer preferences for your Windows account.
For a review before sending, use Print sheet in the main window.

EDIT CUT LINES ON ANY SHEET

Choose Edit lines below the preview, just left of Alignment dot, or press
Ctrl+E. Some Studio imports also offer Saved preview. A sheet with
only a saved thumbnail has no editable paths.

Sheet Maker sheets start with the original colors, profiles and cut order.
You can edit each sticker, hole and perimeter separately. The alignment
dot and registration marks are guides and cannot be assigned to a blade.
Normal printing still leaves out every cut line. The optional test print
follows the edited assignments of the visible colors.

For imported files, Studio cut settings determine colors regardless of the
line's original ink. Both colors will cut when enabled in Print and Cut.

  Red       Studio cut enabled. Default force 38, speed 8, one pass.
  Blue      Studio ignored. Default force 16, speed 8, one pass.
  No color  Skip this line for all cutting.

The selected cutter can limit force and speed. Check the values displayed
in Cut 1 and Cut 2 before starting.

In the preview, click a line or drag a box to select every line the box
touches. To select only the outer line, drag across its edge and stop
short of the inner line. Press Esc before releasing to cancel the drag.

Shift+click a sticker outline or its row to select every copy of that
design when the file identifies it. Shift-drag selects all copies of
the designs touched. Ctrl+Shift adds them to the selection. Ctrl+click
toggles a single line. Other rows retain Shift range selection.
Ctrl+A selects all lines.

Scroll to zoom, right-drag to pan or click Fit selection for a close look.
Press R for red, B for blue, or N or Delete for No color. Dashed gray
lines are visible only in the editor.

Autodetect looks for nested sticker contours and assigns red to the inner
cut and blue to the outer cut. The recognized sheet perimeter stays red.
When a sticker has just its outer line, a separate artwork edge can supply
the inner cut. The app uses the outside of a supported image clip or
transparent PNG. These edges start with No color. An opaque rectangular
frame, registration marks and the alignment dot never become cut lines.
Review each assignment, especially on overlapping designs or open lines.

Use Undo (Ctrl+Z), Restore sheet or Restore imported to revise edits. Apply
changes keeps the choices in this tab, including when you reload the same
unchanged file. Closing the tab or loading changed content clears them.
Cancel discards the current round of edits. The original file stays intact.

IMPORTED SILHOUETTE STUDIO FILES

Print and Cut reads 12 × 12 in and US Letter sheets. Imported Letter
files can be portrait or landscape. Match the orientation in the preview.
Use Registration marks to show or hide the selected machine's pattern.
The checkbox is unavailable if the project has no recognized marks.
When switching from three to four marks, check the lower-right corner
for artwork near the new mark. Print again if the pattern changed.

For supported embedded PNG or JPEG images, leave Art on and check
the preview. Use Print sheet or Print settings to print the original
images and enabled guides at actual size. Saved preview is a thumbnail
and cannot be printed or used to trace cuts. If the preview is missing
artwork or the file is preview-only, right-click its tab and choose
Open in Studio to print there. Check that the printed marks match the
selected cutter before returning to Print and Cut.

Direct cuts require enabled, supported registration marks and valid
paths inside the registered area. Close Studio before using the cutter.
Check every imported assignment, especially the blue lines Studio had
ignored. Hidden colors and No color lines are excluded from cutting.
Some files allow line editing even when direct cutting is unavailable.

PRINTING AT ACTUAL SIZE

In printer preferences, match the active sheet's paper size and
orientation. Use 100% or actual size. Disable fit, reduction and
borderless expansion. Check the paper loaded in the printer too.

For a final review, select the printer and copies and click Print sheet.
Check the size and guides, then click Print. The Windows Print button
in Print settings skips that review. Both methods send one job for the
chosen number of sheets. A paper-size mismatch, clipped ink or a changed
source file stops submission.

Normal printing includes the artwork and the enabled registration marks
and alignment dot. Visible cut lines stay off the print. To print test
outlines, show the desired colors and use the one-job test option in
Print sheet. The option starts unchecked and applies only to that job.
The Windows Print button always omits cut lines.

A Windows job number confirms submission. Check the printer queue before
retrying an interrupted job. Printing never starts a cut.

CALIBRATE REGISTRATION

Use this check for a consistent shift between print and cut. Print one
sheet with five targets and cut a single cross each time you test.
Choose the test size that matches your paper.

  12 × 12 in       Registration-Check.studio3          5.46 in crosses
  Letter           Registration-Check-Letter.studio3   3.71 in crosses

Keep older 2.5 in test prints with their original project. Their target
positions differ.

1. Select your cutter. In Calibrate, choose the paper size and click
   Open test sheet or Show test sheet. Check the marks and print at
   actual size. All five sets of scales print. The selected cross and
   selection box appear only in the preview.
2. Align the sheet with the top left of the 12 × 12 in mat and load it
   top edge first. Reopen Calibrate and check the paper size. Under
   Choose a cross, select a clear target on that print. All five stay
   available. The app does not track earlier cuts or advance for you.
3. In Calibrate, check the selected cross, saved correction and blue
   Force, Speed and Passes. The defaults are 16, 8 and 1. Calibration
   leaves blade depth unchanged. Make sure the mat can move freely.
   When ready, click Cut blue. The cutter starts the selected cross as
   soon as the automatic checks pass. There is no second confirmation.
4. Keep the top of the sheet facing up. Read the tick where the vertical
   cut crosses a black slope on a green X scale. Read the horizontal cut
   on a blue Y scale. Right and down are positive. Left and up are
   negative. The opposite scales let you double-check each reading.
   One tick represents 0.05 mm of error, about 0.002 in.
5. In Calibrate, enter one X and Y pair in Measured cut error.
   For three ticks left and ten down, enter X -3 and Y +10. The next cut
   moves 0.15 mm right and 0.50 mm up relative to the previous cut.
   You can also enter decimal inches or millimeters.
6. Choose Save correction. The dialog stays open. Check Saved correction
   at the top. The measurement fields return to zero so the same error
   is applied only once. Pick another clear target and press Cut blue.
   Last cut sent shows the position and shift used. Enter only the
   remaining error measured on the new cross.

The main window keeps both cut settings cards visible. Its Cut red,
Cut blue and Cut both buttons still open a review before cutting.
Choose a cross appears only in Calibrate. Edit lines lists both strokes
at all five positions. Only the selected position can run. Both strokes
start blue. If you assign one red and one blue, use Cut both on the main
window to run the complete cross. The cross lines never print.

The correction is saved on this PC for the selected USB cutter and applies
to all tabs. Set correction directly replaces the total shift. Reset to
zero takes effect when you save. The limit is 1.00 mm per axis. After a
tool change or calibration in Studio, reset and measure again. If errors
vary across the sheet, check print scale, mat alignment and marks.

On the test sheet the highlighted cross shows the saved shift. The
printed scales stay fixed. Zoom in to see small changes. Sticker previews
show intended alignment. The main window's cut review shows the shift
that will be sent to the cutter. Each sticker and its holes move together.
The sheet perimeter may move less to stay within the registration marks.
The review reports this separately. The app stops if any cut would cross
the perimeter or leave the registered area.

DIRECT USB CUTTING

Supported models are the base CAMEO 3, 4, 5 and 5 Alpha. Earlier models
show an error. The CAMEO 3, 4 and 5 have only been tested in simulation.
Use a disposable print to verify registration, placement, depth and
pressure on your machine. Stay with the cutter while it runs.

1. Close Silhouette Studio. Connect the CAMEO by USB, click Refresh and
   select the cutter. Check cutter reads the machine state without moving
   it. Both cut colors use carriage 1.
2. Align the print at the top left of a compatible 12 × 12 in mat.
   For Letter, leave the extra space at the right and bottom. Keep the
   orientation shown in the preview. Load the mat top edge first and
   keep the mat path clear. The red dot is optional and never cuts.
3. For a registration-only check, open the matching tab, turn on
   Registration marks, choose Scan marks and click Start scan. This works
   with empty holders. Missing or rejected scans block all cuts. A cut
   job scans the sheet again even after a successful test scan.
4. Check the tool and displayed cut settings. CAMEO 3 needs manual tool
   setup and blade depth. CAMEO 4, 5 and 5 Alpha report the tool beside
   both cut titles and below the selector. Click Refresh after a swap.
   The readout also updates when you change cutters and about once a
   minute while the window is active and idle.

   Print and Cut limits force to 33 on CAMEO 3 and 4 and speed to 10 on
   CAMEO 3. For example, a saved red force of 38 displays and cuts at 33
   on a CAMEO 4. Your saved project retains its original settings.

   Any reported tool ID, including an empty holder, can run the paths.
   Custom adapters may report a different tool or no tool. Check the
   actual setup. An empty holder still moves the carriage and mat.

   Blade depth stays unchanged by default. On a machine reporting an
   AutoBlade, choose Set AutoBlade depth in the review only if you want
   the cutter to adjust it for this job.
5. Choose Cut red, Cut blue or Cut both. Review the path count, force,
   speed, passes and calibration. Check the sheet and blade and select
   Start cut. Cut both normally runs red first, then blue, with the
   enabled sheet perimeter last. A single color runs only its own paths.
   Printer copies never multiply a cut. Artwork and guides never cut.

If a tool check fails, the dialog shows the unexpected reply. A pair of
numbers identifies the two holders. A lone status number cannot identify
a tool. Wait for the cutter to settle and close other cutter software.

If a check fails, fix the problem and click Try again in the same dialog.
An initial check returns you to the review. After Start cut or Start scan,
Try again can run that job once the checks pass. In Calibrate it repeats
the selected cross. If any cut may already have been sent, the app blocks
a retry. Inspect the sheet before starting a new job.

Sheet Maker files supply their own profiles. Changes in Print and Cut
apply to the current tab. To save new profile values, use Sheet Maker.
If the file changed on disk, reload the tab and compare it with the print.

The blade stays down for each continuous outline, including repeated
passes around that same outline. The cutter lifts for travel to another
path, including holes or a separate outline on the same sticker. The
review shows the current outline and reports both cutting time and
total job time when the machine returns to ready. Total time includes
registration and the return to start.

Stop sending cancels further transfers. The cutter can finish a queued
contour, including repeated passes. Use the machine controls described
in your model's manual to interrupt motion. Check the sheet and machine
after an interruption. A new job starts at the beginning and can repeat
cuts.

PRINTING AND CUTTING IN SILHOUETTE STUDIO

The .studio3 project includes the selected registration setting and an
editable group per sticker, plus the perimeter and dot if enabled. In
Silhouette Studio, choose Send > Cut by Line Color and check Tool 1 before
cutting.

  Red    38 force / 8 speed / 1 pass    Inner paths and sheet perimeter
  Blue   16 force / 8 speed / 1 pass    Outer sticker paths
  Off    No line                        Artwork and small red dot

Sheet Maker saves force (1 to 40), speed (1 to 30) and passes (1 to 10)
in the project. Changing the registration style leaves these profiles
unchanged. Check your model's limits in Studio before sending. The
default red kiss cut uses more force than the blue through cut. Test
both colors on scrap and adjust for your stock. Sheet Maker itself
never prints or sends a cut.

WORKING WITH TABS

Right-click + to reopen one of your last 10 .studio3 files in a new tab.
The list is saved for your Windows account. Hover over a name to see its
full path. Left-click + to browse for a file.

Print and Cut opens sheets as new tabs in the running preview window.
Opening the same sheet again makes a separate, numbered tab. Each tab
remembers its zoom, position, visible layers, copies and cut settings.

Right-click a tab to open that project in Studio, show it in Explorer,
reload it from disk or close it. Reload Tab reads the saved cut values
again and keeps the view settings. Closing the tab leaves the file intact.

Use the mouse wheel, a horizontal swipe or the arrows to scroll the tab
row. Ctrl+Tab and Ctrl+Shift+Tab switch tabs. Ctrl+T opens the file
chooser. Ctrl+R or F5 reloads. Click X, middle-click or press Ctrl+W
to close a tab.

SOFTWARE LICENSE AND SOURCE CODE

Copyright (C) 2026 Sticker Sheet Maker contributors

Sticker Sheet Maker and Sticker Print and Cut are free software. You may
redistribute and modify them under the GNU General Public License as
published by the Free Software Foundation, version 3 or, at your option,
any later version (GPL-3.0-or-later). Both programs come without warranty.
See LICENSE in this folder for the full terms.

For the matching source and build scripts, download
StickerSheetMaker-Source.zip from the same release as the Windows ZIP.

The software license excludes the sample artwork in
Examples\Log_off2.png. Rights remain with the respective rights holders.
See runtime and licenses\Rust for the bundled software notices.
