// Builds the Drawing Register end-user guide (MJGEN-M+J-00-XX-PC-Z-00-02) as a branded .docx.
// Edit META / REVISIONS / CONTENT below, then: npm install && node build-user-guide.mjs [outputDir]
// Then run export-pdf.ps1 to fill the contents list and write the PDF (see README.md).
//
// Content markup: **bold** inside any string. Blocks:
//   { h1 } { h2 } { p } { bullets: [] } { steps: [] } { note: [title, text] } { code: [] }
//   { table: { widths: [dxa...], head: [], rows: [[]] } }   (widths should add up to 9026)
//   { img: [file in images/, caption, widthFraction] }

import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import {
  Document, Packer, Paragraph, TextRun, Table, TableRow, TableCell, Header, Footer,
  AlignmentType, LevelFormat, HeadingLevel, BorderStyle, WidthType, ShadingType,
  PageNumber, TabStopType, ImageRun, TableOfContents, PageBreak,
} from "docx";

const HERE = path.dirname(fileURLToPath(import.meta.url));

// ---------------------------------------------------------------------------
// Document data
// ---------------------------------------------------------------------------

const META = {
  number: "MJGEN-M+J-00-XX-PC-Z-00-02",
  revision: "E",
  title: "Document and Drawing Register",
  fileTitle: "DRAWING REGISTER USER GUIDE",
  appVersion: "1.9.0",
  appReleased: "21 December 2026",
  summary:
    "A Windows desktop application used by Macleod + Jordan and DCF to build the drawing register for a project " +
    "directly from the issued PDF folders, record every issue and its recipients, and produce transmittals, " +
    "registers and SER document registers as PDF.",
};

const REVISIONS = [
  ["-", "23.01.26", "First issue", "KG", "MJ"],
  ["A", "", "Issued for use", "KG", ""],
  ["B", "16.09.26", "Rewritten for application v1.5.1. Covers folder scan and rescan, revision schemes, Batch Edit distribution, Register / Transmittal / DocReg reports, CSV and Collect Latest PDFs, Check Prints, CMap project picker, DCF company support, automatic updates.", "KG", ""],
  ["C", "18.11.26", "Updated for app v1.7.1", "KG", ""],
  ["D", "21.12.26", "Updated for app v1.8.0: Change date, the register problems banner and Review and fix, Register in the Report box, renamed issue folders followed by Scan.", "KG", ""],
  ["E", "21.12.26", "Updated for app v1.9.0: new issues and late drawings are found without scanning and taken step by step to recipients and transmittal; Batch Edit opens on the picked issue with its recipients ticked; Refresh now shows new issue dates.", "KG", ""],
];

const CONTENT = [
  // ------------------------------------------------------------------ 1
  { h1: "1. Introduction" },
  { h2: "1.1 What the application does" },
  { p: "The Document and Drawing Register reads the dated issue folders under a project's outgoing PDF folder and turns them into a live register. Each PDF filename is read for its document number, revision and description, and each dated folder becomes an issue column. From that register you record who each issue went to and print the transmittal, the full register, or the SER document register." },
  { p: "It replaces the hand-maintained Excel register. The register data lives in small JSON files inside the project folder itself, so anyone with access to the project folder sees the same register." },
  { h2: "1.2 What it is not" },
  { bullets: [
    "It never renames, moves or deletes your issued PDFs when it scans. Files are only touched when you ask: Edit Document with its rename box ticked (section 6.2), Change date, which renames the issue folder (section 6.8), and Collect Latest PDFs, which copies.",
    "It does not email anything. Transmittals are saved as PDF for you to send.",
    "It does not replace the Check Print stamps in Bluebeam. The Check Prints window reads those stamps and reports on them.",
  ] },
  { h2: "1.3 Who it is for" },
  { p: "Engineers and technicians issuing drawings on M+J and DCF projects, and anyone producing a transmittal or SER DocReg. Both companies are supported from the same application; see section 10." },
  { h2: "1.4 Terms used in this guide" },
  { table: { widths: [2000, 7026], head: ["Term", "Meaning"], rows: [
    ["Register", "The project record of documents and their issue history, as shown in the main grid."],
    ["Document", "A drawing, report, certificate or other controlled item identified by its document number, independent of revision."],
    ["Revision", "A dated state of a document, for example C02. Colour coded by stage letter."],
    ["Issue", "A dated release of one or more revisions, recorded with a purpose, method and issuer. One dated folder is one issue."],
    ["Distribution", "The list of companies that received an issue. Set in Batch Edit."],
    ["Transmittal", "The PDF cover sheet for one issue, listing the documents and the distribution."],
    ["DocReg", "The SER-mandated Document Register PDF that accompanies a warrant issue."],
    ["Client No", "The client's own project number, when the client makes us number drawings with it (for example Network Rail)."],
    ["Check Print", "An internal working PDF (CP01, CP02...) used to record review stamps. Never a register document."],
  ] } },

  // ------------------------------------------------------------------ 2
  { h1: "2. Getting Started" },
  { h2: "2.1 Installing" },
  { steps: [
    "Run DrawingRegister-win-Setup.exe. The latest copy is on the GitHub releases page for the M+J repository, and a copy is kept at W:\\05-LIBRARY\\SOFTWARE\\MJ SCRIPTS\\DrawingRegister. The copy on the W: drive may be an older version; it updates itself on first launch.",
    "The installer needs no admin rights. It installs to %LOCALAPPDATA%\\DrawingRegister and adds a Start menu shortcut and a desktop shortcut.",
    "Launch the application. If a newer version exists you are offered it straight away (section 11.1).",
    "Click the gear button **⚙** beside the logo, then **Defaults** beside Company, and set your default company (M+J or DCF) and, optionally, the projects folder the Scan dialog should open in (section 10.2).",
  ] },
  { h2: "2.2 Requirements" },
  { bullets: [
    "Windows 10 or 11, 64-bit. The .NET runtime is bundled; nothing else needs installing for the register itself.",
    "Microsoft Edge WebView2 Runtime for the in-app PDF Preview panel. It is present on any up-to-date Windows 11 machine. If it is missing the app tells you and offers the download link when you press Preview.",
    "Bluebeam Revu, optional. Used by Check Prints to open two prints side by side. PDFs otherwise open in your default PDF viewer.",
    "Read and write access to the project folder. The register files are written next to the issue folders.",
  ] },
  { h2: "2.3 The workflow in one page" },
  { steps: [
    "**Scan PDF Folder** once per project, pointing at the folder that holds the dated issue folders. The register is built and saved.",
    "For each new issue: create a dated folder and copy the PDFs in. Within a minute, or as soon as you switch back to the application, a blue banner says **New issue found**. Press **Add to register**.",
    "The banner then names the next step. **Set recipients** opens Batch Edit on the new issue with the last issue's recipients already ticked; check them and the purpose, method and initials, then Apply Changes.",
    "**Create transmittal** saves the transmittal in the issue folder and opens it.",
    "If a yellow banner says the register has problems, press **Review and fix** (section 6.7).",
  ] },
  { note: ["Data is saved as you go", "Almost every action writes the register files immediately. Save Project exists as a safety net; you do not have to press it before closing."] },

  // ------------------------------------------------------------------ 3
  { h1: "3. The Interface" },
  { p: "The window has four bands: the header with the project name, the toolbar and filter strip, the register grid with an optional PDF preview, and a status bar. A revision timeline strip appears under the grid when a row is selected. The toolbar wraps onto a second line in a narrow window, so every button stays reachable." },
  { h2: "3.1 Header" },
  { table: { widths: [2300, 6726], head: ["Control", "What it does"], rows: [
    ["Logo and project name", "The company logo, then the project name from the project details."],
    ["⚙ gear button (Project settings)", "Opens the project details panel (section 3.2). Project number, client number, discipline, company, revision scheme and Reg No all live there."],
    ["Search box and field picker", "Filters the grid as you type. The picker chooses which column to match: Document No, Description, Package or Type. Matching is contains, not starts-with, and is not case sensitive."],
    ["?", "Opens the About box, which shows the installed version and a link to the GitHub repository."],
  ] } },
  { h2: "3.2 Project details panel" },
  { p: "Press the gear button **⚙** beside the logo to open the panel. Click anywhere outside it to close it; your changes are saved to the project when it closes." },
  { img: ["panel.jpg", "The project details panel, opened from the gear button beside the logo (demo project 19990).", 1] },
  { table: { widths: [2000, 7026], head: ["Field", "What it does"], rows: [
    ["Project", "Project name, shown in the header and printed on reports. Typing here searches the office CMap project list (section 4.4). Free text."],
    ["Project No", "Your project number. Typing here also searches the CMap list. Free text: if the project is not in the list, type the number by hand."],
    ["Client No", "The client's own project number, when their drawing numbers use it (section 4.5). Printed on reports."],
    ["Discipline", "General/Multi-discipline (Z), Civil (C), Structural (S) or Architectural (A). Changing it updates Reg No."],
    ["Company", "M+J Engineers (M+J) or DCF (Glasgow). Changes the logo, colours, Reg No originator and report branding (section 10). The **Defaults** button beside it opens the machine defaults (section 10.2)."],
    ["Revisions", "Legacy, Numeric or Sub-letter / Formal. Controls how new revision codes are generated (section 4.6)."],
    ["Reg No", "Read only. Generated from the project as {Project No}-{M+J or DCF}-00-XX-RE-{Discipline}-00-01. Opening or rescanning a folder no longer resets the discipline."],
  ] } },
  { h2: "3.3 Toolbar" },
  { table: { widths: [1100, 2100, 5826], head: ["Group", "Button", "What it does"], rows: [
    ["File", "Scan PDF Folder", "Choose the project's PDF root folder and build or extend the register (section 4.2). When Report is set to DocReg the button reads Scan DocReg Folder and opens the DocReg folder window instead (section 8.2)."],
    ["File", "Save Project", "Writes project_data.json, project_info.json and distribution_list.json. Normally unnecessary."],
    ["Edit", "Distribution", "Manage the master list of distribution companies for this project (section 7.4). Does not attach anyone to an issue."],
    ["Edit", "Batch Edit", "Set purpose, method, issued-by and distribution for every document on an issue date (section 7.2)."],
    ["Export", "PDF Report", "The report chosen in the Report box: the transmittal for the selected Issue Date, or the whole register. With Report on DocReg it opens the DocReg folder window (section 8)."],
    ["Export", "Export CSV", "The currently visible grid as CSV for Excel (section 8.3)."],
    ["Export", "Collect Latest PDFs", "Copies the latest PDF of every visible document into a new dated folder (section 8.4)."],
    ["View", "Refresh", "Re-reads the current project folder and clears all filters (section 6.1)."],
    ["View", "Rescan Folder", "Reads one already-scanned dated folder again (section 6.1)."],
    ["Review", "Check Prints", "Opens the Check Prints window (section 9)."],
    ["", "Preview", "Toggles the PDF preview panel on the right (section 3.7)."],
    ["", "Remove Entry", "Removes the selected row from the register. The PDF on disk is not deleted."],
  ] } },
  { h2: "3.4 Filter strip" },
  { table: { widths: [2000, 7026], head: ["Control", "What it does"], rows: [
    ["Report", "Transmittal, Register or DocReg. Transmittal prints one issue, so pick its Issue Date first; Register prints every document (section 8.1). Choosing DocReg shows a **DocReg folder...** button and switches Scan PDF Folder and PDF Report to the DocReg folder window (section 8.2). Set it back to Transmittal for normal work."],
    ["Issue Date", "All Dates, or one issue date. Choosing a date filters the grid to that issue, pre-fills Purpose, Method and Issued By from that issue, enables View Distribution and **Change date...**, and shows the recipients under the strip."],
    ["Change date...", "Beside Issue Date. Moves the selected issue to another date and renames its folder to match (section 6.8). Greyed out while Issue Date is on All Dates."],
    ["Subfolder", "Appears only when two folders share the same date. Lets you separate them."],
    ["Purpose", "All, S - Concept Issue, P - Planning Issue, T - Warrant / Tender, C - Construction Issue, A - Approval, I - Information, W - Warrant. The letter badges S P T C A I W light up to show the active purpose."],
    ["Method", "All, E - Email, S - SharePoint, P - Post, H - Hand. Badges E S P H show the active method."],
    ["Issued By", "Two-letter initials, upper case."],
    ["Save Issue Details", "Saves the Issued By initials to every revision on the selected date. See the warning in section 7.3."],
    ["View Distribution", "Read-only summary of who received the selected issue and how many documents each got."],
  ] } },
  { h2: "3.5 The grid" },
  { p: "Fixed columns are DOCUMENT NO, DESCRIPTION, PACKAGE, TYPE, SIZE, LATEST REV and LAST ISSUED. To the right is one narrow column per issue date, newest first, showing the revision issued on that date. A superseded revision shows grey with (S) after it. A blank cell means the document was not in that issue." },
  { img: ["newcol.jpg", "The grid after a construction issue: a new date column on the left of the issue columns, and LATEST REV moved on to C01.", 1] },
  { p: "LATEST REV is the newest revision that has not been superseded. LAST ISSUED is its date. Click a column header to sort. Several rows can be selected with Ctrl-click or Shift-click. The document count in the status bar follows the filters." },
  { table: { widths: [2600, 6426], head: ["Action", "Result"], rows: [
    ["Double-click a row", "Opens the PDF in your default PDF viewer."],
    ["Ctrl + double-click, or F2", "Opens Edit Document."],
    ["Right-click", "Menu: Edit Document, Manage Distribution, Set Paper Size (A0 to A5, applies to all selected rows)."],
    ["Select a row", "Shows the revision timeline under the grid, and the PDF in the Preview panel if it is open."],
  ] } },
  { h2: "3.6 Revision colours" },
  { p: "Revision pills are coloured by the first letter of the code." },
  { table: { widths: [3000, 3000, 3026], head: ["Letter", "Stage", "Colour"], rows: [
    ["S", "Concept Issue", "Blue"],
    ["P", "Planning Issue", "Red"],
    ["T", "Warrant / Tender", "Purple"],
    ["C", "Construction Issue", "Amber"],
    ["Anything else (A, B, I01, 1, 2, -)", "No stage colour", "Company colour: M+J red or DCF green"],
  ] } },
  { h2: "3.7 Revision timeline and PDF preview" },
  { p: "Selecting a row shows a card for each issue of that document under the grid: the date, the revision, purpose, method and initials, and an Edit button that opens Edit Revision Details (section 6.3). Clicking a card opens or previews that revision's PDF." },
  { p: "Preview opens a panel on the right that renders the selected PDF inside the window. The OPEN button in its header opens the same file in your PDF viewer. Drag the splitter to resize. If the file has moved you see FILE NOT FOUND with the path the register expected." },
  { h2: "3.8 Status bar" },
  { p: "Left: the document count and the recipients of the selected issue. Right: the single-letter purpose and method codes, the issuer initials and the selected date." },

  // ------------------------------------------------------------------ 4
  { h1: "4. Setting Up a Project" },
  { h2: "4.1 Folder structure the scan expects" },
  { p: "You point the scan at one root folder. Every folder directly inside it whose name contains an eight-digit date is treated as an issue. PDFs inside a dated folder are collected, including from any sub-folders. PDFs sitting loose in the root are ignored." },
  { img: ["folders.jpg", "One folder per issue, named with the date first, holding the issued PDFs.", 0.8] },
  { code: [
    "W:\\02-PROJECTS\\17700 - FILES\\17749\\02 - ENG\\02 - DRAWINGS\\02 - OUTGOING\\01 - PDF\\01-DRAWING ISSUES",
    "├── project_data.json            (written by the app)",
    "├── project_info.json            (written by the app)",
    "├── distribution_list.json       (written by the app)",
    "├── 20240801-WILL-REVIEW\\",
    "├── 20250514-CONSTRUCTION-ISSUE\\",
    "├── 20250616_CONSTRUCTION ISSUE_C05\\",
    "└── 20260507 - UTILITIES\\",
  ] },
  { p: "The register folder varies between projects. On most engineering jobs it is the PDF folder under 03 - OUTGOING or 02 - OUTGOING; older jobs sometimes have a further 01-DRAWING ISSUES level. The rule is simple: scan the folder that directly contains the dated folders." },
  { note: ["Date folders must contain YYYYMMDD", "The scan looks for eight consecutive digits anywhere in the folder name and reads them as year, month, day. 20260424, 20260424_Tender Issue and 20260424 - Warrant all work. 2026-04-24, 24-04-2026 and 24 April 2026 all fail and the folder is skipped."] },
  { p: "You can save transmittals and registers from this application into the issue folder beside the drawings. The scan ignores any PDF whose name starts with Transmittal, Register or DrawingRegister followed by an underscore or space, so they never appear as documents." },
  { note: ["Renaming an issue folder", "If you rename a dated folder in Explorer, for example to correct its date or a typo, press Scan PDF Folder and choose the same register folder. The issue moves to the new name and date and keeps its purpose, method, issued-by and recipients. Change date (section 6.8) does the same from inside the application."] },
  { h2: "4.2 First scan" },
  { steps: [
    "Press **Scan PDF Folder** (Report must be on Transmittal). The folder picker opens at the current project, else the last folder you used, else the default projects folder from Defaults.",
    "Select the root folder described above and press Select Folder.",
    "A Folder Scan Progress window lists each dated folder as it is read, marked Processed or Skipped (already scanned). Closing this window does not stop the scan.",
    "If some drawings carry a different project number and Client No is empty, you are asked once per number whether to add them and set that number as the Client No (section 4.5).",
    "When it finishes you get one message: Scan Complete with the count of PDF filenames read, or Import Warning listing files that could not be read and why, or Nothing to scan if no dated folders were found.",
  ] },
  { p: "Filenames are never changed by a scan. If a filename does not follow the convention, the file is listed in the Import Warning; rename it yourself if it should be in the register, then Rescan Folder (section 6.1)." },
  { p: "A first scan of a few hundred PDFs takes seconds: the paper size is read from the page size recorded in each PDF rather than by opening every drawing. Later loads read the saved register and are near instant." },
  { h2: "4.3 Files the application writes" },
  { table: { widths: [2700, 2700, 3626], head: ["File", "Where", "Contents"], rows: [
    ["project_data.json", "Scanned root folder", "The register: every document, its revisions and dates, file paths, paper sizes, distribution per date, the list of folders already processed, the checking folder and check-print records."],
    ["project_info.json", "Scanned root folder", "Project number, name, discipline, register number, client number, company and revision scheme."],
    ["distribution_list.json", "Scanned root folder", "The distribution companies and their categories for this project."],
    ["check_print_reservations.json", "Scanned root folder", "CP numbers that have been handed out (section 9)."],
    ["appsettings.json", "%LOCALAPPDATA%\\DrawingRegister", "Your machine defaults: company, default projects folder, last opened folder."],
    ["logs\\app_YYYYMMDD.log", "%LOCALAPPDATA%\\DrawingRegister\\current", "Daily log, seven days kept. See section 11.3."],
  ] } },
  { p: "Do not delete or hand-edit the JSON files in the project folder. If a register is corrupted, see section 11.5. If you copy or move the whole register folder, with its issue folders, the register follows it: the stored file paths are re-pointed to the new location the next time it is scanned." },
  { h2: "4.4 Project number and name (CMap picker)" },
  { p: "After a scan the project number is filled from the PDF filenames, or failing that from the job-number folder in the path, and the project name is looked up from the office CMap project list. Nothing you have already typed is overwritten." },
  { p: "Open the project details panel (gear button **⚙**) to change them. Typing in Project No or Project offers CMap projects whose code or title contains every word you typed. Use the arrow keys and Enter, or click, to fill both boxes. The list is only a suggestion: both boxes stay free text, and you can ignore the list and keep typing." },
  { note: ["Project not in the list?", "Type the number and name by hand. The register works the same either way. The shared list is refreshed from CMap automatically about every hour during office hours, so a brand new job can take an hour to appear. Off the network the picker shows nothing; that is expected."] },
  { h2: "4.5 Client numbers (Network Rail and similar)" },
  { p: "Some clients, Network Rail among them, make us number drawings with their own project number. Record that number as the Client No and the register accepts drawings numbered with it alongside your own project number. It is printed on the transmittal and register." },
  { bullets: [
    "If a scan finds drawings with another project number while Client No is empty, it asks once per number: **Add drawings numbered 190540 and set 190540 as the Client No?** Yes adds them and fills Client No. No leaves them out, and they are listed as a project number mismatch.",
    "Once Client No is set you are not asked again. Drawings with any third number are skipped as a mismatch, which is usually a file in the wrong project folder.",
    "If every drawing in the folder carries the client's number, the first scan may fill Project No with it. Press the gear button **⚙** and put your own project number in Project No and the client's number in Client No.",
  ] },
  { h2: "4.6 Revision scheme" },
  { p: "The scheme decides what code the application proposes when you change a revision's purpose in Edit Revision Details. It is detected from the codes found during the first scan and saved to the project. Once set to Numeric or Sub-letter it is not changed automatically again. Change it in the Revisions box of the project details panel." },
  { table: { widths: [2600, 4000, 2426], head: ["Scheme", "Codes", "Used for"], rows: [
    ["Legacy (A, B, C / P01, C01, T01, I01)", "Stage letter plus two digits: P01, T01, C01, I01. Falls back to plain letters A, B, C when the purpose is not one of Planning, Tender, Construction or Information.", "Standard M+J projects."],
    ["Numeric (1, 2, 3)", "Whole numbers only.", "SSEN-style projects."],
    ["Sub-letter / Formal (1A, 1B → 1)", "Internal drafts 1A, 1B, 1C, then the formal issue drops the letter to 1. Next cycle 2A, 2B, then 2.", "Project 124660 SSEN procedure."],
  ] } },
  { h2: "4.7 Company" },
  { p: "The Company box in the project details panel is set from the project's saved information, else inferred from the register number or filenames (DCF or M+J), else your machine default. Change it for a project owned by the other company; the choice is saved to the project immediately." },

  // ------------------------------------------------------------------ 5
  { h1: "5. File Naming Convention" },
  { p: "The register is only as good as the filenames. The convention follows the M+J Document Numbering System procedure (MJGEN-M+J-00-XX-PC-Z-00-01)." },
  { h2: "5.1 Drawing and document filenames" },
  { code: [
    "{Project}-{Originator}-{Volume}-{Level}-{Type}-{Discipline}-{Package}-{Number}-{Revision}-{DESCRIPTION}.pdf",
    "17749-M+J-V1-F1-DR-S-16-01-C02-WAREHOUSE-FOUNDATION-PLAN.pdf",
  ] },
  { table: { widths: [1500, 4826, 2700], head: ["Field", "Rule", "Example"], rows: [
    ["Project", "5 or 6 digit CMap number (or the client's number, section 4.5)", "17749, 124660"],
    ["Originator", "M+J or DCF", "M+J"],
    ["Volume", "V1, V2 buildings; S1, S2 site; 00 non-drawing documents", "V1"],
    ["Level", "XX not applicable, ZZ multiple, L0, L1, F1, R1 and so on", "F1"],
    ["Type", "DR drawing, CA calculation, RP report, RE register, SK sketch and the rest of the procedure list", "DR"],
    ["Discipline", "S structural, C civil, A architectural, Z general", "S"],
    ["Package", "Two digits, first digit the package of information", "16"],
    ["Number", "Sequential number within the package", "01"],
    ["Revision", "See 5.3. May be omitted on a first issue", "C02"],
    ["Description", "Upper case, words separated by hyphens, underscores or spaces", "WAREHOUSE-FOUNDATION-PLAN"],
  ] } },
  { p: "The document number stored in the register is the first eight fields joined with hyphens, for example 17749-M+J-V1-F1-DR-S-16-01. The seven fields up to Package are mandatory and must be separated by single hyphens; runs of hyphens and spaces around hyphens are tidied automatically." },
  { h2: "5.2 Network Rail document numbers" },
  { p: "Network Rail drawings use a seven-segment number ending in a six-digit document number, with no package. The register reads them as they are:" },
  { code: [
    "190540-M+J-FWM-XXX-DRG-EAR-000001-P01-{DESCRIPTION}.pdf",
    "Document No:  190540-M+J-FWM-XXX-DRG-EAR-000001     Revision: P01     Package: (blank)",
  ] },
  { p: "Minor revisions such as P01.01 are recognised. The leading number is the client's project number, so record it as the Client No (section 4.5). The PACKAGE column is left blank for these documents." },
  { h2: "5.3 Revision codes that are recognised" },
  { table: { widths: [2300, 2600, 4126], head: ["Shape", "Examples", "Notes"], rows: [
    ["Letter + two digits", "S01, P01, T01, C01, I01, W01", "The stage-based scheme. Exactly two digits; S1 or P2 are not read as revisions."],
    ["Letter + two digits + minor", "P01.01, C02.03", "Minor revisions, as used on Network Rail drawings."],
    ["Digits + letter", "1A, 12B", "Sub-letter scheme drafts."],
    ["Single letter", "A, B, C", "Legacy alphabetical."],
    ["Digits", "1, 2, 07", "Numeric scheme."],
  ] } },
  { p: "Codes are upper case only. If the filename has no revision but the folder it sits in ends with REV C01 or similar, that is used. Otherwise the revision is recorded as a dash." },
  { h2: "5.4 Stage-based revision codes" },
  { p: "M+J drawings use a stage letter followed by a two-digit sequence. The letter tells the reader what the issue was for and drives the colour coding in the register. The sequence restarts at 01 for each new stage." },
  { table: { widths: [1100, 2500, 2800, 2626], head: ["Prefix", "Stage", "Purpose in the register", "Examples"], rows: [
    ["S", "Concept", "S - Concept Issue", "S01, S02, S03"],
    ["P", "Planning", "P - Planning Issue", "P01, P02, P03"],
    ["T", "Building Warrant / Tender", "T - Warrant / Tender", "T01, T02, T03"],
    ["C", "Construction", "C - Construction Issue", "C01, C02, C03"],
    ["I", "Information", "I - Information", "I01, I02"],
    ["A", "Approval", "A - Approval", "A01, A02"],
    ["W", "Warrant (legacy)", "W - Warrant", "W01"],
  ] } },
  { p: "A drawing therefore reads, for example, P01, P02, T01, C01, C02 across its life. Only S, P, T and C have their own colour in the grid; I, A and W show in the company colour. When the application generates the next code itself (Edit Revision Details on a Legacy scheme project) it recognises the Planning, Tender, Construction and Information purposes and numbers within that prefix; other purposes fall back to plain letters A, B, C." },
  { h2: "5.5 What the scan guesses, and what to check" },
  { bullets: [
    "Purpose is taken from the revision letter for P01, T01, C01 and I01 style codes, otherwise guessed from words in the filename such as TENDER, WARRANT, PLANNING, CONSTRUCTION or APPROVAL. Anything else defaults to Information. **Always set the purpose in Batch Edit** (section 7.2).",
    "Method defaults to Email, or SharePoint if the folder name contains that word.",
    "Issued By defaults to MJ. Set the real initials in Batch Edit or with Save Issue Details.",
    "Paper size is read from the PDF and rounded to A0 to A4. A size that cannot be read shows as A; fix it with right-click, Set Paper Size.",
  ] },
  { h2: "5.6 SER Document Register files" },
  { p: "A file named DocReg-{ProjectNo}-{YYYYMMDD}.pdf in an issue folder is recognised as a compiled SER Document Register. It is listed in the register with type DOCREG and revision dash. Folders whose path contains SER as a word (for example 05-SER) may hold drawings from more than one project number without the scan refusing them." },

  // ------------------------------------------------------------------ 6
  { h1: "6. Day-to-Day Operations" },
  { h2: "6.1 Scan, Refresh or Rescan?" },
  { table: { widths: [3300, 1900, 3826], head: ["Situation", "Use", "What happens"], rows: [
    ["New project, or opening a project on this machine for the first time", "Scan PDF Folder", "Reads every dated folder and writes the register."],
    ["You created a new dated issue folder and copied PDFs in", "Add to register on the blue banner, or Scan PDF Folder choosing the same register folder", "Reads only the folders it has not seen before and adds the new issue as a date column. Existing history, purposes and distribution are kept."],
    ["You added or replaced a PDF inside a folder that was already scanned", "Add to register on the blue banner, or Rescan Folder", "Pick the folder from the list. Only that folder is re-read and anything new is added to the existing history; nothing already recorded is removed."],
    ["You want to clear every filter and reload the current register", "Refresh", "Re-reads the current project folder, then clears the search and all filters."],
  ] } },
  { p: "While a project is open the application looks at its folder every minute, and whenever you switch back to it. When it finds a new dated folder, or PDFs copied into an issue folder since it was scanned, a blue banner says so. Hover over the banner to see the file names. Press **Add to register** and the drawings are read in, the issue is picked in Issue Date, and the banner moves on to the next step (section 7.1). Press **✕** to hide the banner until something changes." },
  { img: ["new-issue-banner.jpg", "A new issue folder found without pressing Scan.", 1] },
  { note: ["Removed entries are not offered back", "A drawing removed from the register with Remove Entry is only offered again if the file is copied or saved into its folder again. A PDF whose name the application can't read is reported once, in the Import Warning, and then left alone."] },
  { h2: "6.2 Editing a document" },
  { p: "Right-click a row and choose Edit Document, or press F2. You can change Document No, Description, Package, Type and Size. The box **Update source file name to match** is ticked by default; when you change the number or description it renames the latest PDF on disk to Number_DESCRIPTION.pdf, and the File Name Preview shows the new name." },
  { note: ["Untick the rename box for issued drawings", "Issued PDFs should keep the name they were issued under, and the renamed file loses its revision code. Untick Update source file name to match unless you are correcting a file that has not been issued. If a file with the target name already exists the rename fails and the edit is rolled back with the message Failed to rename the file."] },
  { h2: "6.3 Editing a single revision" },
  { p: "Select the row, then press Edit on the relevant card in the timeline strip under the grid. Edit Revision Details lets you change Purpose of Issue, Method of Issue and Issued By for that one issue. Date and revision are read only." },
  { bullets: [
    "Choosing a purpose regenerates the revision code according to the project's revision scheme.",
    "Choosing Superseded marks that issue withdrawn. It stays in the history but is excluded from LATEST REV, LAST ISSUED, Collect Latest PDFs and the Register report.",
    "On a Sub-letter project the dialog also offers Internal draft (1A, 1B) or Formal issue (drops letter).",
  ] },
  { h2: "6.4 Paper size" },
  { p: "Select one or more rows, right-click, Set Paper Size, then A0 to A5. It saves immediately and reports how many documents changed." },
  { h2: "6.5 Removing an entry" },
  { p: "Select the row and press Remove Entry. You are asked to confirm. The row and its history are removed from the register; the PDF on disk is untouched. Only one row is removed at a time. Rescans only ever add, so if the PDF is still in a scanned folder the entry returns on the next Rescan of that folder. Move or delete the file first if it should not be in the register." },
  { h2: "6.6 Opening PDFs" },
  { p: "Double-click a row to open the latest PDF in your default viewer. Click a timeline card to open that specific revision. Use Preview for a quick look without leaving the register." },

  { h2: "6.7 Register problems: Review and fix" },
  { p: "After every scan the register is checked for the problems that most often need a hand. If any are found a yellow banner appears under the filter strip. Press **Review and fix** to see them. Where the application can put a problem right there is a button beside it; otherwise the message says what to do." },
  { img: ["banner.jpg", "The banner shown when the register has problems.", 1] },
  { img: ["problems.jpg", "Review and fix: fix buttons where the application can put it right, instructions where it cannot.", 0.75] },
  { table: { widths: [2600, 1900, 4526], head: ["Problem", "Button", "What to do"], rows: [
    ["Drawings listed twice, the extra entries pointing at a folder that no longer exists", "Remove duplicates", "Usually left by an issue folder renamed in Explorer before version 1.8. The button removes the dead entries and keeps the ones for the folder that exists."],
    ["Drawings that can't be found", "None", "The PDFs were moved, deleted or their folder renamed back. Put them back and press Refresh. If they were never issued, use Remove Entry."],
    ["An issue from the last 30 days with no recipients", "None", "Pick that Issue Date and tick the recipients in Batch Edit (section 7.2)."],
    ["An issue from the last 30 days with no transmittal in its folder", "Create transmittal", "Saves the transmittal in the issue folder, using the purpose, method, issued-by and recipients recorded for that issue. A transmittal dated before the issue, left over from a date change, does not count."],
  ] } },
  { p: "Issues older than 30 days are not checked for recipients or transmittals, so older projects are not flagged for issues that predate the application." },
  { h2: "6.8 Changing an issue date" },
  { p: "Use this when drawings were issued on a different day from the one the folder says, for example when an issue prepared on the 18th went out on the 21st." },
  { steps: [
    "Pick the issue in **Issue Date**. If two folders share the date, pick the folder in Subfolder too.",
    "Press **Change date...** beside Issue Date.",
    "Choose the new date. The window shows each folder that will be renamed, old name to new name.",
    "Close any drawings you have open from that folder, then press **Change date**.",
    "When asked, choose **Yes** to create the transmittal for the new date. It is saved in the renamed folder and opens.",
  ] },
  { img: ["change-date.jpg", "Change Issue Date, showing the folder rename before anything changes.", 0.62] },
  { p: "The issue keeps its purpose, method, issued-by and recipients. Nothing is renamed if a folder with the new name already exists or a file in the folder is open; the message says which. A transmittal saved for the old date stays in the folder, and the problems banner asks for a new one until it is created." },

  // ------------------------------------------------------------------ 7
  { h1: "7. Issuing Documents and Distribution" },
  { h2: "7.1 Issue workflow" },
  { steps: [
    "**Create the issue folder** inside the register folder, named with the date first: 20261116-CONSTRUCTION-ISSUE or 20261116_TENDER ISSUE_T02.",
    "**Copy the issued PDFs** into it, correctly named and with the new revision in the filename.",
    "**Press Add to register** on the blue New issue found banner (section 6.1). The issue is added and picked in Issue Date, so the grid shows only that issue. Read any Import Warning: it lists files that were not added and why.",
    "**Press Set recipients** on the banner. Batch Edit opens on the issue with the last issue's recipients ticked (7.2). Check them and Purpose, Method and Issued By, then Apply Changes.",
    "**Press Create transmittal** on the banner. The transmittal is saved in the issue folder and opens for you to check and send.",
    "The banner shows the issue as done. Press **✕** to close it, or **Open folder** to go to the issue folder.",
    "**Issued on a different day?** Use Change date (section 6.8) rather than renaming the folder by hand.",
  ] },
  { img: ["next-step-banner.jpg", "After Add to register the banner names the next step for the issue.", 1] },
  { p: "You can still do each step by hand: Scan PDF Folder, then pick the date, Batch Edit, and PDF Report with Report on Transmittal. If a drawing is copied into the issue folder later, the banner offers it too, and asks for the transmittal again because the old one doesn't list it." },
  { h2: "7.2 Batch Edit" },
  { p: "Batch Edit Drawing Properties is the one place where recipients are attached to an issue. It opens on the date picked in Issue Date, or on the newest issue when All Dates is selected." },
  { img: ["batch-edit-recipients.jpg", "Batch Edit on a new issue: the last issue's recipients are ticked, and the note above them says so.", 0.82] },
  { bullets: [
    "Filter By: **Issue Date** is the default and the right choice for issuing. Subfolder and Date and Subfolder are for separating two folders that share a date.",
    "Edit Properties: Purpose, Method and Issued By, each with an Update tick box. Only ticked properties are written. Purpose is stored as its stage letter (S, P, T, C, A, I, W).",
    "Distribution: the companies already recorded for the issue are ticked. A new issue has the recipients of the latest earlier issue ticked instead, and the note above the list gives its date; untick anyone this issue didn't go to. The ticked list replaces the issue's list when you apply, so unticking everyone clears it. Select All and Clear All are provided.",
    "Affected Documents lists what will be changed. Apply Changes writes it, saves and closes the window.",
    "To change only the recipients, untick all three Update boxes and Apply Changes.",
  ] },
  { h2: "7.3 Save Issue Details" },
  { p: "The Save Issue Details button on the filter strip validates Purpose, Method and Issued By but writes only the Issued By initials to every revision on the selected date. Use it to correct initials quickly. To change purpose or method use Batch Edit, or Edit Revision Details for one document." },
  { h2: "7.4 Distribution companies" },
  { p: "Press Distribution on the toolbar, or right-click a row and choose Manage Distribution, to maintain the project's company list. Add Company asks for a name and a category (Client, Contractor, Council, Consultant, Supplier, Other, or type your own). Edit and Delete act on the selected company. Changes are saved as you make them. The list is per project and is stored in distribution_list.json in the register folder; it is not shared between projects." },
  { h2: "7.5 View Distribution" },
  { p: "With a date selected, View Distribution shows the recipients grouped by category with the number of documents each received. It is read only." },
  { img: ["distinfo.jpg", "View Distribution for one issue.", 0.62] },

  // ------------------------------------------------------------------ 8
  { h1: "8. Reports and Exports" },
  { h2: "8.1 PDF Report: Register and Transmittal" },
  { p: "PDF Report produces the report chosen in the Report box." },
  { table: { widths: [1500, 2000, 2826, 2700], head: ["Report", "How to get it", "Contents", "Suggested filename"], rows: [
    ["Register", "Report on Register", "Every document in the project with its latest live revision and date. On-screen filters are ignored.", "Register_{RegNo}_{YYYYMMDD}.pdf"],
    ["Transmittal", "Report on Transmittal and an Issue Date selected", "The documents in that issue, with the issue block: transmittal number, date, distribution, purpose, method, issued by.", "Transmittal_{RegNo}_{YYYYMMDD}.pdf"],
  ] } },
  { p: "Both are A4 landscape with the company logo and colours. The register is dated today. The transmittal is dated with the issue date, whenever you print it, and its number is RegNo-TyyMMdd from that date. With Report on Transmittal and Issue Date on All Dates, PDF Report asks you to pick the issue instead of printing anything. If no recipients are recorded for the issue you are warned and asked whether to create the transmittal anyway; normally answer No and set the distribution in Batch Edit first. You choose where to save; for a transmittal the Save dialog opens in the issue folder. The PDF opens when saved. If the target file is open in another program the report is saved with (1) appended instead." },
  { img: ["transmittal.jpg", "A transmittal: issue block with distribution, purpose, method and issuer, then the documents in the issue.", 0.62] },
  { h2: "8.2 SER DocReg (DocReg folder window)" },
  { p: "The SER Document Register is built from one folder of PDFs, normally the folder holding the warrant set, and can list architect and other external drawings next to our own. It does not use the grid." },
  { steps: [
    "Set **Report** to DocReg. A **DocReg folder...** button appears, and Scan PDF Folder becomes Scan DocReg Folder.",
    "Press **DocReg folder...** (or PDF Report) to open the window on the current project folder, or Scan DocReg Folder to pick a folder first. In the window, **Browse...** chooses another folder and **Scan** reads it again.",
    "The window lists every PDF in that folder and in any dated folders directly inside it. DocReg PDFs already exported there are left out. Opened on the register folder, that is every issued PDF from every issue, so Browse to the folder holding the warrant set, or untick what is not wanted.",
    "Review each row. INCLUDE, GROUP (M+J drawings or Architect / external), DOCUMENT NO, DESCRIPTION, REV, PACKAGE, TYPE, SIZE and ISSUE DATE can be edited; PARSED PROJECT, ORIGINAL FILE and NOTE are for checking. Select a row to see its original filename and any parsing note under the list.",
    "Check Project no, Project name and Discipline above the list, then press **Export DocReg** and save the PDF.",
  ] },
  { bullets: [
    "Our own drawings are read with the naming convention in section 5 and, where the document number and revision match the register, the issue date, package, type and size are filled from it. A note flags any in-house drawing whose project number differs from the export project number.",
    "Architect filenames are read on a best-effort basis, for example 2207 - A-100 - GROUND FLOOR PLAN - Rev C or A-100_GROUND_FLOOR_PLAN_Rev_C. Anything unrecognised is listed with the whole filename as its number and a note. Check every architect row.",
    "Edits apply to this export only. Source PDFs are never renamed and nothing is added to the register. Scanning again discards your edits, after asking.",
    "The PDF is titled SER DOCUMENT AND DRAWING REGISTER, with an M+J DRAWINGS section and an ARCHITECT / EXTERNAL DRAWINGS section, each sorted by document number. The suggested name is DocReg-{ProjectNo}-{YYYYMMDD}.pdf in the scanned folder. The app refuses to save over one of the source drawings.",
  ] },
  { h2: "8.3 Export CSV" },
  { p: "Exports the visible grid to CSV for Excel: the fixed columns plus one column per issue date. With All Dates selected the suggested name is DrawingRegister_{ProjectNo}_{date}.csv; with a date selected it is Transmittal_{ProjectNo}_{date}.csv. You are offered to open it when done." },
  { h2: "8.4 Collect Latest PDFs" },
  { p: "Copies the latest non-superseded PDF of every document currently visible in the grid into a new folder named Latest Drawings YYYY-MM-DD HH-mm under a location you choose. Filter the grid first if you want a subset. Documents with no file or a missing file are listed as skipped." },
  { h2: "8.5 Scheduled check-print status report" },
  { p: "A separate command-line tool, DrawingRegister.CheckPrintReport.exe, writes the check-print status of a project to CSV without opening the application. It takes the project folder, the checking folder and the output CSV path, and is intended for Windows Task Scheduler. Ask the application owner if you need it set up." },

  // ------------------------------------------------------------------ 9
  { h1: "9. Check Prints" },
  { p: "Check Prints reads the internal checking PDFs for the project, works out each one's status from the stamps applied in Bluebeam, joins that to the register, and hands out the next CP number. It is opened from the Check Prints toolbar button and needs a project loaded." },
  { h2: "9.1 Check print filenames" },
  { p: "A check print is the drawing filename with a CP token in the description, at its start or end: 17749-M+J-S1-XX-DR-C-96-01-C01 UTILITIES LAYOUT CP01.pdf. CP numbers are two digits and run per document across revisions, so a drawing can go P01-CP01, T01-CP02, T01-CP03. Files that do not match the convention still appear, flagged, but cannot use the CP buttons." },
  { h2: "9.2 Using the window" },
  { steps: [
    "Press **Select Folder** and choose the project's checking folder (typically 03 - CHECKING). It is remembered with the project.",
    "Press **Scan**. Every PDF under that folder is read. The window also rescans itself when files change in the folder.",
    "Use the **Show** filter: All check prints, Needs checking (FC), Needs technician (COMMENTS), Needs review (UNKNOWN / CONFLICT), Checked (AWC / APPD).",
    "Select a row and press **Next CP for selected drawing**. The next number is reserved, the suggested filename is shown and copied to the clipboard. Save the new print with that name.",
    "**Compare with previous CP** opens the previous and selected prints side by side in the application. **Open both in Bluebeam** opens them as two tabs in Revu, or in your default viewer if Revu is not found.",
    "**Export CSV** writes the full (unfiltered) list.",
  ] },
  { h2: "9.3 Statuses" },
  { table: { widths: [1500, 2900, 4626], head: ["Status", "Meaning", "How it arises"], rows: [
    ["FC", "No stamp found", "No stamp annotations in the PDF. Not proof it has not been checked."],
    ["AWC", "Approved with comments", "Approved with Comments stamp, or a lone CHECKED stamp."],
    ["APPD", "Approved", "Approved stamp."],
    ["COMMENTS", "Checked, technician action required", "Comments, For Comment, Not Approved, Revise, Revise and Resubmit or Rejected stamp."],
    ["UNKNOWN", "Review required", "Stamps present but none recognised."],
    ["CONFLICT", "Review required", "Two different verdict stamps on one print."],
  ] } },
  { p: "Back-drafted is a separate tick, set when a BACK DRAFTED stamp is present. Markup author and date come from the most recent stamp and are whatever Bluebeam recorded. Queue reason explains why a print is or is not outstanding, for example Approved but not distributed, or Superseded revision." },
  { p: "Rows are ordered by urgency: FC first, then COMMENTS, CONFLICT, UNKNOWN, AWC, then the rest. Double-click a row to open the PDF." },
  { note: ["CP numbers are never reused", "Allocation is always highest plus one, across all users, and a reserved number is consumed even if the file is never saved. Gaps are normal."] },

  // ------------------------------------------------------------------ 10
  { h1: "10. M+J and DCF" },
  { h2: "10.1 Company selection" },
  { p: "Both companies run from the same application. Selecting DCF (Glasgow) in the Company box of the project details panel switches the logo, turns the interface and uncoloured revision pills green, regenerates Reg No with DCF as originator, and brands the PDF reports with the DCF logo and colours. Selecting M+J Engineers (M+J) reverses it. The choice is saved with the project." },
  { table: { widths: [3000, 3000, 3026], head: ["", "M+J", "DCF"], rows: [
    ["Company label", "M+J Engineers (M+J)", "DCF (Glasgow)"],
    ["Originator in Reg No and filenames", "M+J", "DCF"],
    ["Brand colour", "Red", "Green"],
  ] } },
  { h2: "10.2 Defaults" },
  { p: "The **Defaults** button beside Company in the project details panel opens Organization & Server Settings, which holds two machine-wide settings saved to appsettings.json in your local profile." },
  { bullets: [
    "Default Company / Organization: the company used for new projects and when a project has none recorded.",
    "Default Server / Projects Folder: optional. When set, Scan PDF Folder opens here if there is no current or last-used folder. Set it to the top of the projects share, for example W:\\02-PROJECTS.",
  ] },
  { p: "Save Settings writes them with no confirmation. A change of default company applies to the current window only if no project is loaded; otherwise it applies to the next project you open." },

  // ------------------------------------------------------------------ 11
  { h1: "11. Updates, Logs and Troubleshooting" },
  { h2: "11.1 Automatic updates" },
  { p: "On every launch the application checks the M+J GitHub releases. If a newer version exists you see Update Available with the release notes and a Yes/No prompt. Yes downloads it with a progress bar, then the application restarts into the new version. After an update the first launch shows a What's New box with the release notes. If the check fails, for example off the network, nothing is shown." },
  { note: ["Close Bluebeam before accepting an update", "Programs opened from the register, such as Bluebeam, can hold the application folder open. On versions before 1.5.1 this made the update appear to install and then roll back, prompting again at every launch. If you are stuck in that loop on an older version, close Bluebeam and any PDF viewer, accept the update once more, or run the Setup.exe again."] },
  { h2: "11.2 Where things are" },
  { table: { widths: [2200, 6826], head: ["Item", "Location"], rows: [
    ["Application", "%LOCALAPPDATA%\\DrawingRegister"],
    ["Your settings", "%LOCALAPPDATA%\\DrawingRegister\\appsettings.json"],
    ["Logs", "%LOCALAPPDATA%\\DrawingRegister\\current\\logs\\app_YYYYMMDD.log"],
    ["Register data", "project_data.json, project_info.json, distribution_list.json in the scanned folder"],
    ["Installer and releases", "GitHub releases for the M+J repository; a copy at W:\\05-LIBRARY\\SOFTWARE\\MJ SCRIPTS\\DrawingRegister"],
    ["CMap project list", "W:\\05-LIBRARY\\SOFTWARE\\MJ SCRIPTS\\Timesheet\\Projects\\project_aliases.json. Refreshed from CMap automatically about every hour during office hours; it can also be refreshed by dragging a CMap Export Projects CSV onto Update projects.bat in the Timesheet folder."],
  ] } },
  { h2: "11.3 Logs" },
  { p: "A daily log is kept for seven days in the logs folder above. It records scans, timings and any errors with their stack trace. Attach the day's log when reporting a problem." },
  { h2: "11.4 Common questions" },
  { table: { widths: [3000, 6026], head: ["Problem", "Cause and fix"], rows: [
    ["A new drawing is not in the register", "Wait for the blue banner or switch away and back, then press Add to register. A file moved (not copied) into a scanned folder isn't noticed: use Rescan Folder on that folder. If the folder name has no YYYYMMDD date, rename it. Check the Import Warning for files that were skipped."],
    ["The blue banner keeps offering a file I don't want in the register", "Move the file out of the issue folder, or press ✕ to hide the banner until something changes."],
    ["Nothing to scan: no valid new date folders found", "You selected an individual issue folder, or the folder names have no eight-digit date. Select the parent folder that contains the dated folders."],
    ["Scan PDF Folder opened the DocReg folder window", "Report is set to DocReg. Set Report back to Transmittal and scan again."],
    ["A file was skipped: Filename format not recognised", "The name does not have the seven hyphen-separated fields. Rename it to the convention and Rescan Folder. The application does not rename files for you."],
    ["Asked to set another number as the Client No", "Drawings in the folder use a different project number. Answer Yes if it is the client's number (section 4.5); No if the files are in the wrong project."],
    ["Project number mismatch", "A PDF with a number that is neither the Project No nor the Client No is in the folder. Move it out, correct Client No, or if it is a genuine SER multi-project folder make sure SER appears in the folder path."],
    ["Two issues on the same day are mixed", "Keep them in two folders. The Subfolder dropdown appears when a date has more than one folder and lets you separate them, including on the transmittal."],
    ["Purpose or method did not change after Save Issue Details", "That button saves initials only. Use Batch Edit."],
    ["Recipients missing from the transmittal, or a No recipients selected warning", "Distribution is set per date in Batch Edit. Select the date, open Batch Edit, check the ticked companies, Apply Changes."],
    ["The PDF Report gave me a register, not a transmittal", "Report was on Register. Set Report to Transmittal and pick the Issue Date."],
    ["PDF Report says Choose the issue", "Report is on Transmittal and Issue Date is on All Dates. Pick the issue's date, or set Report to Register for the whole register."],
    ["The drawings went out on a different day from the folder date", "Pick the issue and use Change date (section 6.8). It renames the folder, moves the issue and makes the new transmittal."],
    ["A drawing appears twice on the same date after a folder was renamed", "Press Review and fix and choose Remove duplicates (section 6.7)."],
    ["A yellow banner says the register has problems", "Press Review and fix (section 6.7). Each problem has a button or says what to do."],
    ["Preview says WebView2 Runtime Required", "Install the Microsoft Edge WebView2 Runtime from the link shown, or double-click to open PDFs externally."],
    ["FILE NOT FOUND in the preview or on double-click", "The PDF has been moved or renamed outside the register. Put it back, or Rescan Folder so the register learns the new name. If its whole folder was renamed, Scan PDF Folder picks the issue up under the new name."],
    ["My project is not in the CMap list", "Type the number and name by hand; both boxes are free text. New jobs reach the list within about an hour. Off the network the picker shows nothing."],
    ["Bluebeam did not open from Check Prints", "Revu was not found. Make Revu the default PDF application, or check it is installed under Program Files\\Bluebeam Software."],
    ["Update keeps asking again", "See 11.1. Close Bluebeam and PDF viewers, then accept the update."],
  ] } },
  { h2: "11.5 Recovering a damaged register" },
  { steps: [
    "Close the application.",
    "In the register folder, rename project_data.json, project_info.json and distribution_list.json to keep a copy.",
    "Open the application and Scan PDF Folder on the same folder. The register is rebuilt from the PDFs.",
    "Re-enter the project details and the distribution companies, and re-apply distribution per issue in Batch Edit. Purpose and initials are re-guessed from filenames and will need checking.",
  ] },
  { h2: "11.6 Support" },
  { p: "Report problems to the application owner (KG) with the version from the About box, the project folder path, the day's log file and what you were doing. Feature requests and bugs are tracked in the GitHub repository linked from the About box." },
];

// ---------------------------------------------------------------------------
// Rendering (brand: macleod-jordan-brand skill)
// ---------------------------------------------------------------------------

const RED = "E40046", BLACK = "000000", GREY = "7F7F7F", LIGHT = "F2F2F2", TINT = "FDE7EC";
const FONT = "Arial", BODY = 20, SMALL = 18; // half-points
const CONTENT_WIDTH = 9026; // A4 width 11906 - 2 x 1440 margins
const DOC_LABEL = `${META.number} rev${META.revision}`;

const runs = (text, base = {}) =>
  String(text).split(/(\*\*[^*]+\*\*)/).filter(Boolean).map((part) =>
    part.startsWith("**")
      ? new TextRun({ text: part.slice(2, -2), font: FONT, size: BODY, ...base, bold: true })
      : new TextRun({ text: part, font: FONT, size: BODY, ...base }));

const para = (text, opts = {}) => new Paragraph({ spacing: { before: 60, after: 100 }, ...opts, children: runs(text) });

const border = { style: BorderStyle.SINGLE, size: 4, color: "BFBFBF" };
const borders = { top: border, bottom: border, left: border, right: border };
const cell = (text, width, { head = false, shade } = {}) => new TableCell({
  borders,
  width: { size: width, type: WidthType.DXA },
  shading: head ? { fill: RED, type: ShadingType.CLEAR } : shade ? { fill: shade, type: ShadingType.CLEAR } : undefined,
  margins: { top: 60, bottom: 60, left: 100, right: 100 },
  children: [new Paragraph({ children: runs(text, head ? { size: SMALL, bold: true, color: "FFFFFF" } : { size: SMALL }) })],
});

const table = ({ widths, head, rows }) => new Table({
  width: { size: CONTENT_WIDTH, type: WidthType.DXA },
  columnWidths: widths,
  rows: [
    new TableRow({ tableHeader: true, cantSplit: true, children: head.map((h, i) => cell(h, widths[i], { head: true })) }),
    ...rows.map((r) => new TableRow({ cantSplit: true, children: r.map((t, i) => cell(t, widths[i])) })),
  ],
});

const note = ([title, text]) => {
  const red = { style: BorderStyle.SINGLE, size: 8, color: RED };
  return new Table({
    width: { size: CONTENT_WIDTH, type: WidthType.DXA },
    columnWidths: [CONTENT_WIDTH],
    rows: [new TableRow({ cantSplit: true, children: [new TableCell({
      borders: { top: red, bottom: red, left: red, right: red },
      shading: { fill: TINT, type: ShadingType.CLEAR },
      margins: { top: 80, bottom: 80, left: 140, right: 140 },
      children: [
        new Paragraph({ spacing: { after: 40 }, children: [new TextRun({ text: title, font: FONT, size: BODY, bold: true, color: RED })] }),
        new Paragraph({ children: runs(text) }),
      ],
    })] })],
  });
};

const code = (lines) => lines.map((line, i) => new Paragraph({
  indent: { left: 360 },
  spacing: { before: i === 0 ? 80 : 0, after: i === lines.length - 1 ? 120 : 0 },
  children: [new TextRun({ text: line, font: FONT, size: SMALL, color: "404040" })],
}));

function jpegSize(buf) {
  for (let i = 2; i < buf.length;) {
    const marker = buf[i + 1], len = buf.readUInt16BE(i + 2);
    if (marker >= 0xc0 && marker <= 0xc3) return { h: buf.readUInt16BE(i + 5), w: buf.readUInt16BE(i + 7) };
    i += 2 + len;
  }
  throw new Error("Not a JPEG with a SOF marker");
}

let figure = 0;
const image = ([file, caption, fraction = 1]) => {
  const data = fs.readFileSync(path.join(HERE, "images", file));
  const { w, h } = jpegSize(data);
  const width = Math.round(600 * fraction); // ~6.25 in at 96 dpi = full content width
  figure += 1;
  return [
    new Paragraph({ alignment: AlignmentType.CENTER, keepNext: true, spacing: { before: 120, after: 40 },
      children: [new ImageRun({ type: "jpg", data, transformation: { width, height: Math.round(width * h / w) },
        altText: { title: caption, description: caption, name: file } })] }),
    new Paragraph({ alignment: AlignmentType.CENTER, spacing: { after: 160 },
      children: [new TextRun({ text: `Figure ${figure}: ${caption}`, font: FONT, size: 16, italics: true, color: GREY })] }),
  ];
};

let listInstance = 0;
const list = (items, reference) => {
  listInstance += 1;
  const instance = listInstance;
  return items.map((t) => new Paragraph({ numbering: { reference, level: 0, instance }, spacing: { before: 30, after: 30 }, children: runs(t) }));
};

const heading = (text, level) => new Paragraph({
  heading: level,
  pageBreakBefore: level === HeadingLevel.HEADING_1,
  keepNext: true,
  border: level === HeadingLevel.HEADING_1 ? { bottom: { style: BorderStyle.SINGLE, size: 8, color: RED, space: 4 } } : undefined,
  children: [new TextRun({ text, font: FONT, bold: true, color: RED, size: level === HeadingLevel.HEADING_1 ? 30 : 24 })],
});

const render = (block) => {
  if (block.h1) return [heading(block.h1, HeadingLevel.HEADING_1)];
  if (block.h2) return [heading(block.h2, HeadingLevel.HEADING_2)];
  if (block.p) return [para(block.p)];
  if (block.bullets) return list(block.bullets, "bullets");
  if (block.steps) return list(block.steps, "numbers");
  if (block.table) return [table(block.table), new Paragraph({ spacing: { after: 60 }, children: [] })];
  if (block.note) return [note(block.note), new Paragraph({ spacing: { after: 60 }, children: [] })];
  if (block.code) return code(block.code);
  if (block.img) return image(block.img);
  throw new Error(`Unknown block: ${JSON.stringify(block)}`);
};

const logo = fs.readFileSync(path.join(HERE, "images", "mj_logo.jpeg"));
const logoRun = (width) => new ImageRun({ type: "jpg", data: logo, transformation: { width, height: Math.round(width * 124 / 607) },
  altText: { title: "Macleod + Jordan", description: "M+J logo", name: "MJLogo" } });

const cover = [
  new Paragraph({ spacing: { before: 240, after: 360 }, children: [logoRun(250)] }),
  new Paragraph({ spacing: { after: 60 }, children: [new TextRun({ text: "USER GUIDE", font: FONT, bold: true, size: 22, color: RED, characterSpacing: 40 })] }),
  new Paragraph({ spacing: { after: 80 }, children: [new TextRun({ text: META.title, font: FONT, bold: true, size: 44, color: RED })] }),
  new Paragraph({ spacing: { after: 240 }, border: { bottom: { style: BorderStyle.SINGLE, size: 18, color: RED, space: 6 } },
    children: [new TextRun({ text: `${DOC_LABEL}  |  Application version ${META.appVersion}`, font: FONT, size: 22, italics: true, color: GREY })] }),
  para(META.summary, { spacing: { after: 240 } }),
  new Table({
    width: { size: CONTENT_WIDTH, type: WidthType.DXA },
    columnWidths: [1100, 1100, 4426, 1200, 1200],
    rows: [
      new TableRow({ tableHeader: true, children: ["Revision", "Date", "Notes", "Prepared By", "Approved By"].map((h, i) => cell(h, [1100, 1100, 4426, 1200, 1200][i], { head: true })) }),
      ...REVISIONS.map((r) => new TableRow({ cantSplit: true, children: r.map((t, i) => cell(t, [1100, 1100, 4426, 1200, 1200][i])) })),
    ],
  }),
  new Paragraph({ spacing: { after: 200 }, children: [] }),
  note(["Which version is this guide for?", `This guide describes version ${META.appVersion}, released ${META.appReleased}. The version is shown in the window title bar and in the About box (the ? button top right). The application updates itself from the M+J GitHub releases, so a later version may differ in detail.`]),
  new Paragraph({ children: [new PageBreak()] }),
  new Paragraph({ spacing: { after: 160 }, children: [new TextRun({ text: "Contents", font: FONT, bold: true, size: 30, color: RED })] }),
  new TableOfContents("Contents", { hyperlink: true, headingStyleRange: "1-2" }),
  new Paragraph({ spacing: { before: 200 }, children: [new TextRun({ text: "Right-click the contents list and choose Update Field if the page numbers are blank.", font: FONT, size: 16, italics: true, color: GREY })] }),
];

const greyRun = (text) => new TextRun({ text, font: FONT, size: 16, color: GREY });

const doc = new Document({
  creator: "Macleod + Jordan",
  title: `${META.title} User Guide`,
  description: `${DOC_LABEL} for application v${META.appVersion}`,
  styles: {
    default: { document: { run: { font: FONT, size: BODY, color: BLACK } } },
    paragraphStyles: [
      { id: "Heading1", name: "Heading 1", basedOn: "Normal", next: "Normal", quickFormat: true,
        run: { size: 30, bold: true, font: FONT, color: RED }, paragraph: { spacing: { before: 120, after: 160 }, outlineLevel: 0 } },
      { id: "Heading2", name: "Heading 2", basedOn: "Normal", next: "Normal", quickFormat: true,
        run: { size: 24, bold: true, font: FONT, color: RED }, paragraph: { spacing: { before: 220, after: 80 }, outlineLevel: 1 } },
    ],
  },
  numbering: { config: [
    { reference: "bullets", levels: [{ level: 0, format: LevelFormat.BULLET, text: "\u2022", alignment: AlignmentType.LEFT,
      style: { paragraph: { indent: { left: 600, hanging: 300 } }, run: { color: RED } } }] },
    { reference: "numbers", levels: [{ level: 0, format: LevelFormat.DECIMAL, text: "%1.", alignment: AlignmentType.LEFT,
      style: { paragraph: { indent: { left: 600, hanging: 300 } }, run: { color: RED, bold: true } } }] },
  ] },
  sections: [{
    properties: { page: { size: { width: 11906, height: 16838 }, margin: { top: 1800, right: 1440, bottom: 1300, left: 1440, header: 600, footer: 500 } } },
    headers: { default: new Header({ children: [
      new Paragraph({ tabStops: [{ type: TabStopType.RIGHT, position: CONTENT_WIDTH }],
        children: [logoRun(120), greyRun(`\t${META.title}  |  User Guide`)] }),
      new Paragraph({ spacing: { before: 40 }, border: { bottom: { style: BorderStyle.SINGLE, size: 12, color: RED, space: 1 } }, children: [] }),
    ] }) },
    footers: { default: new Footer({ children: [new Paragraph({
      tabStops: [{ type: TabStopType.RIGHT, position: CONTENT_WIDTH }],
      border: { top: { style: BorderStyle.SINGLE, size: 6, color: RED, space: 4 } },
      children: [
        greyRun(`Macleod + Jordan  |  ${DOC_LABEL}  |  Application v${META.appVersion}`),
        greyRun("\tPage "), new TextRun({ children: [PageNumber.CURRENT], font: FONT, size: 16, color: GREY }),
        greyRun(" of "), new TextRun({ children: [PageNumber.TOTAL_PAGES], font: FONT, size: 16, color: GREY }),
      ],
    })] }) },
    children: [...cover, ...CONTENT.flatMap(render)],
  }],
});

const outDir = process.argv[2] ?? path.join(process.env.OneDriveCommercial ?? process.env.OneDrive ?? HERE, "");
const outFile = path.join(outDir, `${META.number} ${META.fileTitle} rev${META.revision}.docx`);
fs.writeFileSync(outFile, await Packer.toBuffer(doc));
console.log(outFile);
