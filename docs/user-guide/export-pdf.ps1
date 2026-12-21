# Fills the contents list in the generated .docx and saves a matching .pdf beside it, using Word (no LibreOffice here).
# Usage: pwsh -File export-pdf.ps1 "<path to guide>.docx"
param([Parameter(Mandatory)][string]$DocxPath)

$docx = (Resolve-Path $DocxPath).Path
$pdf = [IO.Path]::ChangeExtension($docx, '.pdf')
$word = New-Object -ComObject Word.Application
$word.Visible = $false
$word.DisplayAlerts = 0
try {
    $doc = $word.Documents.Open($docx, $false, $false)
    foreach ($toc in $doc.TablesOfContents) { $toc.Update() }
    $doc.Fields.Update() | Out-Null
    $doc.Save()
    $doc.ExportAsFixedFormat($pdf, 17)   # 17 = wdExportFormatPDF
    $doc.Close($false)
    $pdf
}
finally {
    $word.Quit()
    [Runtime.InteropServices.Marshal]::ReleaseComObject($word) | Out-Null
}
