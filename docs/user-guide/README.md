# User guide

Generator for the end-user guide `MJGEN-M+J-00-XX-PC-Z-00-02 DRAWING REGISTER USER GUIDE rev<X>`.

- `build-user-guide.mjs`: the whole guide. Document data (`META`, `REVISIONS`, `CONTENT`) is at the top; the rendering code below it applies the M+J brand.
- `images/`: the M+J logo and the screenshots. Screenshots are cropped from the tutorial videos in `C:\ClaudeCode\drawingregister-tutorials\out` (fictional demo project 19990).
- `export-pdf.ps1`: fills the contents list and writes the PDF through Word.
- `documented-version.txt`: the app `major.minor` the guide describes. `UserGuideVersionTests` fails when it falls behind the csproj.

## New revision

1. Edit `CONTENT` to match the app. Check every claim against `MainWindow.xaml(.cs)` and the dialogs.
2. In `META`, bump `revision`, `appVersion` and `appReleased`. Add a row to `REVISIONS`.
3. Build and export:

   ```powershell
   cd docs\user-guide
   npm install
   node build-user-guide.mjs              # or: node build-user-guide.mjs <outputDir>
   .\export-pdf.ps1 "$env:OneDriveCommercial\MJGEN-M+J-00-XX-PC-Z-00-02 DRAWING REGISTER USER GUIDE revC.docx"
   ```

4. Set `documented-version.txt` to the new `major.minor`.

## Output

The `.docx` goes to `%OneDriveCommercial%` (`C:\Users\<you>\OneDrive - MacLeod and Jordan`) unless you pass a folder. The file name comes from `META`, so earlier revisions are never overwritten.

`export-pdf.ps1` opens the `.docx` in Word through COM (there is no LibreOffice on these machines), updates the contents list, saves the `.docx`, then calls `ExportAsFixedFormat` to write the `.pdf` beside it. Close the guide in Word first. Before sharing, render the PDF pages and check the layout, branding and images.
