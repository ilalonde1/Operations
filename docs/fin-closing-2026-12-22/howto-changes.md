# Financials how-to scripts: every line changed

Line numbers are those of the originals (howto-before) and of the Codex table. Code at 86c73dc1. "extra" = not one of the 128 entries. Comment lines at the top of each script were also updated.

## Changed or removed

| Script | Line | Codex | Before | After | Code |
|---|---|---|---|---|---|
| analytics | 14 | extra | "subtitle": "Which jobs earn best, and why" | "subtitle": "Which jobs bring in the most fee per hour" | ProjectAnalyticsService.cs (fee, hours per job); AnalyticsModels.cs:219. not in the 128: subtitle; the rate is total fee per hour, not earnings |
| analytics | 17 | PARTLY | "overview": "Analytics and Insights looks back at every past job. [pause] Here is how to see which kinds of job, client and project manager earn the most per hour." | "overview": "Analytics and Insights looks back at our jobs, past and current. [pause] Here is how to see which kinds of job, and which project managers, bring in the most fee per hour." | ProjectAnalyticsService.cs:181-184 (WHERE has no status test); FilterBar.cs:25-34 (no client view) |
| analytics | 18 | PARTLY | "closing": "That's it. [pause] Pick a view, narrow the jobs, and read the cards. Help explains every number." | "closing": "That's it. [pause] Pick a view, narrow the jobs, and read the cards. Help explains the numbers." | HistoricalAnalyticsHelpWindow.xaml:13-200 |
| analytics | 24 | PARTLY | "Projects: every job, one row each." | "Projects: one row per job. It opens on the jobs with hours and a fee; pick Every job to include the rest." | HistoricalAnalyticsViewModel.cs:848; FilterBar.cs:70 (default filter), quick pick "Every job" |
| analytics | 27 | TRUE | "Fee Bands: totals by job size. Construction Type: totals by structural system. YoY Trend: year by year." | "Fee Bands: totals by job size. Construction Type: totals by structural system. YoY Trend: totals by the year a job was opened; a job with no opening date in Deltek, as most older ones have none, is in no row." | YearTrendService.cs:13-14,54; FilterBar.cs:60 |
| analytics | 33 | WRONG | "Which projects?, Who? and What kind? narrow the jobs every view and card uses." | "Which projects?, Who? and What kind? narrow the jobs on the views and cards. Performance Summary and the Firm billable figure do not follow them." | HistoricalAnalyticsViewModel.cs:190,213,780; HistoricalAnalyticsWindow.xaml:338 |
| analytics | 34 | PARTLY | "Fee earned per hour: low, typical and high across the jobs shown; typical is the median job's fee per production hour." | "Project fee per hour: low, typical and high across the jobs shown with 50 hours or more. It is a job's total fee, billed or not yet, per hour of engineering and drafting; typical is the middle job." | HistoricalAnalyticsWindow.xaml:302-305; HistoricalAnalyticsViewModel.cs:916 on; AnalyticsModels.cs:219 |
| analytics | 35 | WRONG | "Budget estimate accuracy: how often the budget estimate came within plus or minus fifty percent of the hours a finished job took. Typical error is how far off the median estimate was." | "Budget estimate accuracy: how often a finished job took between half and one and a half times the hours estimated. Typical error is how far the middle job's hours were from its estimate." | HistoricalAnalyticsViewModel.cs:980-1003 (actual 50-150% of estimate; error is a share of the estimate) |
| analytics | 37 | PARTLY | "Help (top right) is a plain-English guide to every number." | "Help (top right) is a plain-English guide to the numbers." | HistoricalAnalyticsHelpWindow.xaml:13-200 |
| analytics | 63 | PARTLY | "say": "Analytics and Insights opens in its own window: every past job, with totals by project manager, size, type and year." | "say": "Analytics and Insights opens in its own window: past and current jobs, with totals by project manager, size, type and year." | ProjectAnalyticsService.cs:181-184 (no status test in WHERE) |
| analytics | 78 | PARTLY | "say": "Projects: every job, one row each." | "say": "Projects: one row per job, with hours and a fee." | HistoricalAnalyticsViewModel.cs:848 |
| analytics | 103 | PARTLY | "say": "The cards sum up the jobs shown: the fee earned per hour, and how close the budget estimates came." | "say": "The cards sum up the jobs shown: the project fee per hour, and how close the budget estimates came." | HistoricalAnalyticsWindow.xaml:305,322 |
| analytics | 104 | extra | "point": {"name": "FEE EARNED PER HOUR (low / typical / high)", "type": "Text"} | "point": {"name": "PROJECT FEE PER HOUR (low / typical / high)", "type": "Text"} | HistoricalAnalyticsWindow.xaml:305. step 8 target: the card was renamed |
| analytics | 133 | TRUE | "say": "YoY Trend: year by year." | "say": "YoY Trend: by the year the job was opened." | YearTrendService.cs:13-14 |
| budgets | 17 | PARTLY | "overview": "Every project has an hours budget. [pause] Here is how to see where each job stands, and how its budget is set." | "overview": "Every project with a fee has an hours budget. [pause] Here is how to see where each job stands, and how its budget is set." | AnalyticsThresholds.cs:67-69 (no fee: 0 hours) |
| budgets | 24 | WRONG | "A budget entered in Deltek is used as it is. Otherwise it is set one of two ways: from how long similar past jobs took, or from the job's fee divided by the target fee per hour." | "An hours budget is set one of two ways: from the job's fee, before any overage, divided by the target fee per hour, or from how long similar past jobs took. A budget entered in Deltek is not read." | FinancialsService.cs:436-437,458-489; FinancialsWindow.xaml:1170; BillingSql.cs:112-118 (overage not in the budget) |
| budgets | 27 | PARTLY | "The target fee per hour is the firm's median fee per hour. The engineering and drafting rates split the hours between the two." | "The target fee per hour is a setting the firm chooses, not a measured figure. The engineering and drafting rates split the hours between the two." | FinancialsWindow.xaml:310; SharedOptions.cs:18 |
| budgets | 28 | WRONG | "Budget Src on each project says where its budget comes from: Deltek (entered in Vantagepoint), Peers (similar closed projects), or Formula (fee divided by target rate)." | "Budget Src on each project says how its budget was set: Target Rate (fee divided by target rate), Peers (similar closed projects), or Formula (fee divided by target rate, for a job with fewer than three similar ones)." | FinancialsService.cs:24-28,469,481,487; FinancialsWindow.xaml:1169-1170 |
| budgets | 29 | WRONG | "Only Formula budgets change with the target rate." | "Target Rate and Formula budgets change with the target rate. Peers budgets do not." | FinancialsService.cs:467-469,485-487 |
| budgets | 64 | WRONG | "say": "Budget Src says where each budget comes from: entered in Deltek, from similar past jobs, or the formula." | "say": "Budget Src says how each budget was set: from the target rate, from similar past jobs, or by the formula." | FinancialsService.cs:469,481,487 |
| budgets | 76 | WRONG | "say": "Without a Deltek budget, one of two ways: from how long similar past jobs took, or the fee, divided by the target fee per hour." | "say": "It is one of two ways: from how long similar past jobs took, or the fee, divided by the target fee per hour." | FinancialsService.cs:458-489 |
| budgets | 82 | PARTLY | "say": "Fee divided by target rate is the default. [pause] The target is the firm's median fee per hour." | "say": "Fee divided by target rate is the default. [pause] The target is a setting the firm chooses." | FinancialsWindow.xaml:310; SharedOptions.cs:18 |
| firm | 16 | PARTLY | "overview": "Financials shows the firm's money, live from Deltek. [pause] Here is where to find what we billed, what is unbilled, who owes us, and what is coming." | "overview": "Financials shows the firm's money, read from Deltek. [pause] Here is where to find what we billed, what is unbilled, who owes us, and what is coming." | FinancialsService.cs:88 (kept 15 minutes),576 |
| firm | 24 | PARTLY | "All active: every active job, on the hot list or not." | "All active: every active job, on the hot list or not. The P&L Report, Partner Financials and Clients do not change with this choice." | GlProfitLossView.xaml.cs, PartnerFinancialsViewModel.cs, GlProfitLossService.cs (0 uses of the hot list); FinancialsService.cs:997-1000,1128 |
| firm | 25 | PARTLY | "Last refreshed: when the numbers were last read from Deltek. Refresh reads them again." | "Last refreshed: when the numbers were last read from Deltek. Refresh reads them again. The P&L Report has its own Refresh." | FinancialsService.cs:576; FinancialsViewModel.cs:798-903; GlProfitLossView.xaml:114 |
| firm | 26 | TRUE | "Executive Summary: revenue, billings, AR and delivery." | "Executive Summary: cash, billings, AR, net income and delivery." | ExecutiveSummaryService.cs:300,391,578,682,742; 906-907 (no revenue trend) |
| firm | 28 | TRUE | "Partner Financials: billings by partner, year over year." | "Partner Financials: billings by partner, year over year. A job's billing, in every year, is under the partner on that job today." | PartnerFinancialsViewModel.cs:432 |
| firm | 29 | TRUE | "Clients: fee, billings, AR aging and project history per client. In Collections is AR held apart, under a collections case." | "Clients: fee, billings, AR aging and project history per client." | PausedFeatures.cs:16; FinancialsWindow.xaml:2016 |
| firm | 30 | WRONG | "Revenue Forecast: 24 months billed, and 12 months ahead from the current pace and the active backlog." | "Revenue Forecast: 24 months billed, and 12 months ahead from the firm's own billing pace, trend and season. The backlog is shown beside it and is not used in it." | FinancialsService.cs:1457 on; FinancialsViewModel.cs:229-247,370-396; FinancialsWindow.xaml:427 |
| firm | 31 | PARTLY | "KPI Dictionary: what each number means and how it is worked out. Search by name, key, definition or query." | "KPI Dictionary: what the numbers mean and how they are worked out. Search by name, key, definition or query." | MetricDefinitions/*.cs; FinancialMetricDictionaryWindow.xaml.cs:69-88 |
| firm | 81 | TRUE | "say": "Executive Summary: revenue, billings, AR and delivery." | "say": "Executive Summary: cash, billings, AR, net income and delivery." | ExecutiveSummaryService.cs:300,391,578,682,742; 906-907 |
| firm | 105 | WRONG | "say": "Revenue Forecast: two years billed, and a year ahead, from the current pace and the active backlog." | "say": "Revenue Forecast: two years billed, and a year ahead, from our own billing pace, trend and season." | FinancialsViewModel.cs:229-247,370-396; FinancialsWindow.xaml:427 |
| grades | 26 | WRONG | "Two things count, over the last 24 months: how much of the person's available time is billable (40% of the score), and how much their jobs earn per hour for their size (60%)." | "Two things count, on the jobs worked on in the last 24 months: how much of the person's available time is billable (40% of the score), and their estimated effect on what their jobs bill per hour for their size, with teammates accounted for (60%). What a job bills per hour is taken over its whole life." | EmployeePerformanceService.cs:39,107; ContributionModel.cs:48; HistoricalAnalyticsViewModel.cs:193-196; PerformanceScoring.cs:90 |
| grades | 29 | PARTLY | "Grades use every job, so the project filters do not apply on this view." | "Grades use the jobs worked on in the last 24 months. The project filters do not apply on this view." | HistoricalAnalyticsViewModel.cs:190,213 |
| grades | 30 | PARTLY | "Every grade shows a likely range." | "Every grade has a likely range, shown in the person's details and on the review sheet." | GradeReasoning.cs:58; GradeReviewSheet.cs:26 |
| grades | 37 | PARTLY | "It is steady, not luck: measured on alternate quarters, or on two separate halves of a person's jobs, people land in nearly the same place." | "Billable time is steady, not luck: on alternate quarters, people land in almost the same order. The value of their work is less steady: two separate halves of a person's jobs agree only in part." | GradeTrust.cs:31 (0.90 and 0.58) |
| grades | 38 | PARTLY | "It predicts: grades from 2020-24 picked out who did better on new jobs in 2025-26." | "It predicts: results from 2023-24 matched 2025-26 well for billable time, and moderately for the value of work on new jobs." | GradeTrust.cs:32 (0.81 and 0.39; 2023-24, not 2020-24) |
| grades | 39 | PARTLY | "One rule for everyone, partners included. Location makes no difference." | "One rule for everyone on this grade, partners included. Location makes no difference. The PM and DM views have a separate grade, for the jobs a person manages." | GradeTrust.cs:46-47; FinancialCaveats.cs:45 |
| grades | 40 | WRONG | "It says how sure it is, and data that failed these tests is not used. The full tests are in Help and on each review sheet." | "It says how sure it is, and data that failed these tests is not used in it. The test results are in Help and on each review sheet." | GradeTrust.cs:36,47; HistoricalAnalyticsHelpWindow.xaml:160; GradeReviewSheet.cs:70 |
| grades | 46 | PARTLY | "Review sheet (PDF) makes one page for the person selected: the grade in plain words, how the score is made, the actions to improve, and the evidence behind it." | "Review sheet (PDF) makes a PDF for the person selected: the grade in plain words, how the score is made, any actions to improve, and the evidence behind it." | GradeReviewSheet.cs:49,70 (no page limit; actions only when there are any) |
| grades | 71 | PARTLY | "say": "Performance Summary grades each engineer and drafter, from every job." | "say": "Performance Summary grades each engineer and drafter, on their last two years of jobs." | HistoricalAnalyticsViewModel.cs:213; ContributionModel.cs:48 |
| grades | 85 | WRONG | "say": "Two things count, over two years: how much of their time is billable, and how much their jobs earn per hour for their size." | "say": "Two things count, over two years: how much of their time is billable, and their effect on what their jobs bill per hour for their size." | HistoricalAnalyticsViewModel.cs:193-196; ContributionModel.cs:48 |
| grades | 91 | PARTLY | "say": "Why you can trust this grade: it is steady, not luck. It predicts. It is one rule for everyone, partners included." | "say": "Why you can trust this grade: billable time is steady, and it predicts. The value of work, less so. It is one rule for everyone, partners included." | GradeTrust.cs:31-32,46 |
| grades | 108 | PARTLY | "say": "Review sheet makes one page of it, for a review." | "say": "Review sheet makes a PDF of it, for a review." | GradeReviewSheet.cs:49,70 |
| staff-collections | 15 | extra | "title": "Staff Utilization and Collections" | "title": "Staff Utilization" | PausedFeatures.cs:16. not in the 128: title |
| staff-collections | 16 | extra | "subtitle": "Who is loaded, and what AR is in legal recovery" | "subtitle": "Who has been fully loaded, and who may have room" | PausedFeatures.cs:16. not in the 128: subtitle |
| staff-collections | 19 | PARTLY | "overview": "Two windows of their own. [pause] Staff Utilization shows who is fully loaded and who has room. Collections shows the AR under legal recovery." | "overview": "Staff Utilization has a window of its own. [pause] It shows who has been fully loaded, and who may have room." | PausedFeatures.cs:16; StaffUtilizationWindow.xaml.cs:384 (hours already worked) |
| staff-collections | 20 | PARTLY | "closing": "That's it. [pause] Staff Utilization for who has room; Collections for the AR held apart." | "closing": "That's it. [pause] Hours against the target show who may have room; billable shows the share spent on project work." | PausedFeatures.cs:16; StaffUtilizationWindow.xaml.cs:286,384 |
| staff-collections | 27 | TRUE | "Utilization %: the period's average hours per week against 37.5. High is 90% and up, fully loaded or working overtime; Normal is 60 to 89%; Low is under 60%, bandwidth may be available." | "Hours vs Target %: the hours worked in the period against a 37.5 hour week, with leave taken out of both. High is 90% and up, fully loaded or working overtime; Normal is 60 to 89%; Low is under 60%, bandwidth may be available." | StaffUtilizationWindow.xaml:342; StaffUtilizationWindow.xaml.cs:384,420 |
| staff-collections | 28 | PARTLY | "Billable %: the share of the period's hours posted to billable labour codes. Good is 85% and up; Fair 65 to 84%; Low under 65%." | "Billable % (all hours): the share of all the period's hours, leave included, posted to billable labour codes on real jobs. Good is 85% and up; Fair 65 to 84%; Low under 65%." | StaffUtilizationWindow.xaml:313; StaffUtilizationWindow.xaml.cs:285-286,352 |
| staff-collections | 29 | TRUE | "Trend: up is ramping, across is stable, down is easing." | "Trend: up is ramping, across is stable, down is easing. A dash means there is no trend to show." | StaffUtilizationWindow.xaml.cs:391; StaffUtilizationWindow.xaml:403 |
| staff-collections | 34 | TRUE | "title": "Collections" | (removed: Collections is paused) | PausedFeatures.cs:16 |
| staff-collections | 36 | PARTLY | "AR balances under legal recovery: lien, foreclosure or write-off. They are left out of the regular AR aging alert." | (removed: Collections is paused) | PausedFeatures.cs:16 |
| staff-collections | 37 | TRUE | "Active only shows the active cases; untick it for all of them." | (removed: Collections is paused) | PausedFeatures.cs:16 |
| staff-collections | 38 | TRUE | "In the Financials window, the Clients view shows each client's active AR and the AR in collections side by side." | (removed: Collections is paused) | PausedFeatures.cs:16; FinancialsWindow.xaml:2016 |
| staff-collections | 76 | TRUE | "say": "Utilization: ninety percent and up is fully loaded. Under sixty, there may be room." | "say": "Hours versus target: ninety percent and up is fully loaded. Under sixty, there may be room." | StaffUtilizationWindow.xaml:342; StaffUtilizationWindow.xaml.cs:420 |
| staff-collections | 77 | extra | "point": {"name": "Utilization %", "type": "Text"} | "point": {"name": "Hours vs Target %", "type": "Text"} | StaffUtilizationWindow.xaml:342. step 3 target: the column was renamed |
| staff-collections | 82 | extra | "point": {"name": "Billable %", "type": "Text"} | "point": {"name": "Billable % (all hours)", "type": "Text"} | StaffUtilizationWindow.xaml:313. step 4 target: the column was renamed |
| staff-collections | 87 | extra | "point": {"name": "Target: 37.5 hrs/wk  ·  Trend: ↑ ramping  → stable  ↓ easing", "type": "Text"} | "point": {"name": "Target: 37.5 hrs/wk less leave*", "type": "Text"} | StaffUtilizationWindow.xaml:403; maker HumanDriver.cs:NameMatches. step 5 target: the legend text changed; found by its first words |
| staff-collections | 97 | PARTLY | "say": "Collections: AR under lien, foreclosure or write-off, kept out of the regular AR aging alert." | (removed: Collections is paused) | PausedFeatures.cs:16; FinancialsWindow.xaml:458 |
| staff-collections | 106 | PARTLY | "say": "Each case shows the client, its status, the amount, and who opened and last updated it." | (removed: Collections is paused) | PausedFeatures.cs:16 |
| staff-collections | 111 | TRUE | "say": "Show the active cases only, or all of them." | (removed: Collections is paused) | PausedFeatures.cs:16 |
| overview | 11 | PARTLY | "overview": "Financials shows the firm's money and work, live from Deltek. [pause] Here is where to look, and what each part tells you." | "overview": "Financials shows the firm's money and work, read from Deltek. [pause] Here is where to look, and what each part tells you." | FinancialsService.cs:88,576 |
| overview | 20 | PARTLY | "Which kinds of job earn best: Analytics & Insights." | "Which kinds of job bring in the most fee per hour: Analytics & Insights." | AnalyticsModels.cs:219; HistoricalAnalyticsWindow.xaml:305 |
| overview | 22 | PARTLY | "Who is fully loaded: Staff Utilization. AR under legal recovery: Collections." | "Who has been fully loaded: Staff Utilization." | PausedFeatures.cs:16; StaffUtilizationWindow.xaml.cs:384 |
| overview | 29 | WRONG | "Every number is read from Deltek. Last refreshed says when. The numbers in the videos are the ones on the day they were filmed." | "The numbers are read from Deltek or worked out from it. Last refreshed says when. The numbers in the videos are the ones on the day they were filmed." | FinancialsService.cs:458-489 (budgets worked out); FinancialsViewModel.cs:229-247 (forecast worked out); FinancialsService.cs:576 |
| overview | 55 | PARTLY | "say": "Analytics and Insights looks back at every past job, and grades each engineer and drafter." | "say": "Analytics and Insights looks back at our past and current jobs, and grades each engineer and drafter." | ProjectAnalyticsService.cs:181-184 (no status test in WHERE) |
| overview | 60 | PARTLY | "say": "Each grade says why you can trust it." | "say": "The screen says why you can trust the grades." | HistoricalAnalyticsWindow.xaml:378 (one box for all grades) |
| overview | 65 | extra | "function": "People and collections" | "function": "People" | PausedFeatures.cs:16. not in the 128: part name |
| overview | 66 | PARTLY | "say": "Staff Utilization shows who is fully loaded, and who has room." | "say": "Staff Utilization shows who has been fully loaded, and who may have room." | StaffUtilizationWindow.xaml.cs:384 (hours already worked) |
| overview | 71 | PARTLY | "say": "Collections shows the AR under lien, foreclosure or write-off." | (removed: Collections is paused) | PausedFeatures.cs:16; FinancialsWindow.xaml:458 |

Also removed with Collections: steps 7 to 9 of staff-collections (lines 95 to 114) and step 7 of overview (lines 70 to 74).

## Read again and left as they were

| Script | Line | Codex | Words | Why | Code |
|---|---|---|---|---|---|
| analytics | 22 | TRUE | "title": "The views" | seven views | FilterBar.cs:25-34 |
| analytics | 25 | TRUE | "PM Summary: totals by project manager. DM Summary: totals by drafting manager." | grouped by manager | PmPerformanceService.cs:8-20; DmPerformanceService.cs:9 |
| analytics | 26 | TRUE | "Performance Summary: staff grades and actions. It has its own video." | grades, reasons, actions | HistoricalAnalyticsViewModel.cs:SetEmployeeSummaryDetail |
| analytics | 31 | TRUE | "title": "What the words mean" | heading | HistoricalAnalyticsWindow.xaml:285-345 |
| analytics | 36 | PARTLY | "Click a row for its details on the right." | every view's grid fills the details panel | HistoricalAnalyticsWindow.xaml.cs (SelectionChanged of each grid) |
| analytics | 72 | TRUE | "say": "These cards pick how to look at the projects." | view picker | FilterBar.cs:25-34 |
| analytics | 85 | TRUE | "say": "Narrow the jobs by which projects, who ran them, and what kind." | filters exist | HistoricalAnalyticsWindow.xaml:168-228 |
| analytics | 98 | TRUE | "say": "Or search by job number or name." | right | HistoricalAnalyticsViewModel.cs (ApplyFilter, search on number or name) |
| analytics | 109 | TRUE | "say": "PM Summary: totals by project manager." | right | PmPerformanceService.cs:8 |
| analytics | 115 | TRUE | "say": "DM Summary: totals by drafting manager." | right | DmPerformanceService.cs:9 |
| analytics | 121 | TRUE | "say": "Fee Bands: totals by job size." | right | HistoricalAnalyticsViewModel.cs:RecomputeFeeBands |
| analytics | 127 | TRUE | "say": "Construction Type: totals by structural system." | right | HistoricalAnalyticsViewModel.cs:RecomputeConstructionTypeSummary |
| analytics | 139 | TRUE | "say": "What do all these numbers mean? [pause] Help is a plain-English guide." | right | HistoricalAnalyticsHelpWindow.xaml:13 |
| budgets | 18 | PARTLY | "closing": "That's it. [pause] Overview shows where each job stands. Budget assumptions shows how its hours budget was set." | panel shows the method and rates | FinancialsWindow.xaml:245-343 |
| budgets | 22 | TRUE | "title": "How an hours budget is set" | heading | FinancialsService.cs:458-489 |
| budgets | 25 | PARTLY | "Fee divided by target rate is the default. The card under How are hours budgets set? shows which one is in use now." | the card now shows the method applied, not the one picked | FinancialsViewModel.cs:49-52; FinancialsWindow.xaml:255-265 |
| budgets | 26 | TRUE | "With similar past jobs, the rates are used only for a job with fewer than three similar ones." | three is the cut-off | AnalyticsThresholds.cs:59; FinancialsService.cs:478-488 |
| budgets | 58 | PARTLY | "say": "Overview lists every project: its fee, hours spent, hours budgeted, and billing." | every job in the list picked; same words as the card | FinancialsService.cs:590-640 |
| budgets | 70 | TRUE | "say": "How are hours budgets set? [pause] Budget assumptions shows the method, and the rates behind it." | right | FinancialsWindow.xaml:245-343 |
| budgets | 87 | PARTLY | "say": "The engineering and drafting rates split the hours between the two. [pause] Change a rate, then Recalculate, to see the effect." | true of the default method the video shows | FinancialsService.cs:467-468; FinancialsWindow.xaml.cs:RecalculateBtn_Click |
| firm | 17 | PARTLY | "closing": "That's the firm at a glance. [pause] Pick a view, read the totals, and if a number is unclear, look it up in the KPI Dictionary." | advice, right | FinancialMetricDictionaryWindow.xaml.cs:69-88 |
| firm | 21 | TRUE | "title": "What the words mean" | heading | FinancialsWindow.xaml:206-240 |
| firm | 23 | TRUE | "Hot list: only the jobs on the Deltek hot list. This is where the window starts." | right; active jobs only | FinancialsViewModel.cs:43; FinancialsService.cs:641 |
| firm | 27 | TRUE | "P&L Report: revenue, expenses and net income." | right | GlProfitLossView.xaml:212-255 |
| firm | 57 | PARTLY | "say": "First, which projects. [pause] Hot list shows only the jobs on the Deltek hot list. All active shows every active job." | right for the hot list and all active; note 24 now says what does not change | FinancialsService.cs:636-641 |
| firm | 63 | PARTLY | "say": "The numbers come from Deltek. This says when they were last read." | now the time the read finished, so the line is right | FinancialsService.cs:576 |
| firm | 69 | TRUE | "say": "These cards pick what the window shows." | right | FinancialsWindow.xaml:387-434 |
| firm | 75 | PARTLY | "say": "Overview: every project's fee, hours and billing, with the totals under Money, Hours and Remaining work." | the three headings exist | FinancialsWindow.xaml:525-533 |
| firm | 87 | TRUE | "say": "P and L Report: revenue, expenses and net income." | right | GlProfitLossView.xaml:212-255 |
| firm | 93 | TRUE | "say": "Partner Financials: billings by partner, year over year." | right; note 28 says whose | PartnerFinancialsViewModel.cs:432 |
| firm | 99 | TRUE | "say": "Clients: fee, billings, AR aging and project history, per client." | right | FinancialsService.cs:1128 on |
| firm | 112 | TRUE | "say": "Not sure what a number means? [pause] Tools, then KPI Dictionary." | right | FinancialsWindow.xaml:162-170 |
| firm | 122 | PARTLY | "say": "Search by name, key, definition or query, and it says what the number is and how it is worked out." | right for what the search finds | FinancialMetricDictionaryWindow.xaml.cs:69-88; its Technical Query panel, xaml:122 |
| grades | 18 | PARTLY | "overview": "Performance Summary grades each engineer and drafter against the typical person in the same role. [pause] Here is how to read a grade, and why you can trust it." | right; note 28 gives the minimum | PerformanceScoring.cs:ScoreWithinRole |
| grades | 19 | PARTLY | "closing": "That's it. [pause] Seventy-five is typical for the role. Click a name for the reasons and the actions, and use the review sheet in a review." | right | PerformanceScoring.cs:88-95; GradeReasoning.cs:58 |
| grades | 23 | TRUE | "title": "How a grade is made" | heading | PerformanceScoring.cs |
| grades | 25 | PARTLY | "Each engineer and drafter is compared with the typical person in the same role, engineering or drafting." | right | PerformanceScoring.cs:ScoreWithinRole |
| grades | 27 | PARTLY | "75 is typical for the role, a B. Above 75 is better than typical; below has room to improve." | same words as the screen | HistoricalAnalyticsViewModel.cs:191; EmployeeSummaryRow.cs:172 |
| grades | 28 | TRUE | "A person needs at least 500 production hours in that time to get a grade." | a minimum; a billed job with a team is needed too | EmployeePerformanceService.cs:40 |
| grades | 31 | PARTLY | "Trend, in each person's details, compares billable time in the last four quarters with the four before. It is shown for reviews and is not part of the score." | right; not in the score | EmployeeTrend.cs; HistoricalAnalyticsViewModel.cs:721 |
| grades | 35 | TRUE | "title": "Why you can trust this grade" | heading on the screen | GradeTrust.cs:22 |
| grades | 44 | TRUE | "title": "The review sheet" | heading | GradeReviewSheet.cs |
| grades | 47 | TRUE | "It is saved in Documents, in KOR Review Sheets." | right | HistoricalAnalyticsWindow.xaml.cs:ReviewSheet_Click |
| grades | 80 | PARTLY | "say": "Seventy-five is typical for the person's role, a B. [pause] Above that is better than typical; below has room to improve." | same words as the screen | HistoricalAnalyticsViewModel.cs:191; EmployeeSummaryRow.cs:172 |
| grades | 96 | PARTLY | "say": "And every grade shows a likely range." | a grade is now given only with a measured value, so each has a range | GradeReasoning.cs:58 |
| grades | 102 | TRUE | "say": "Click a name to see why, and what to do to improve." | right | HistoricalAnalyticsViewModel.cs:SetEmployeeSummaryDetail |
| grades | 113 | PARTLY | "say": "The full method, and the tests behind it, are under Help." | Help now carries the method and the test results | HistoricalAnalyticsHelpWindow.xaml:148-165 |
| staff-collections | 24 | TRUE | "title": "Staff Utilization" | heading | StaffUtilizationWindow.xaml:6 |
| staff-collections | 26 | PARTLY | "Hours per staff member over the last 12 weeks, against a 37.5 hour week. Pick another period above the grid." | right | StaffUtilizationPeriod.cs:Weeks12, WeekTarget |
| staff-collections | 30 | WRONG | "This Week and 4-Wk Avg always cover the last 7 and 28 days." | RIGHT NOW: exactly 7 and 28 dates ending today, nothing later | StaffUtilizationPeriod.cs:55-61 |
| staff-collections | 62 | PARTLY | "say": "Staff Utilization: each person's hours over the last twelve weeks, against a thirty-seven and a half hour week." | right | StaffUtilizationPeriod.cs:Weeks12, WeekTarget |
| staff-collections | 71 | TRUE | "say": "Pick how far back the hours reach." | right | StaffUtilizationWindow.xaml:126 |
| staff-collections | 81 | PARTLY | "say": "Billable: the share of their hours on billable work." | right | StaffUtilizationWindow.xaml.cs:285-286 |
| staff-collections | 86 | TRUE | "say": "The bands are explained at the bottom." | right | StaffUtilizationWindow.xaml:378-403 |
| overview | 12 | TRUE | "closing": "Now watch the video for the part you need." | right | the five scripts |
| overview | 16 | TRUE | "title": "Where to look" | heading | FinancialsWindow.xaml:384-468 |
| overview | 18 | PARTLY | "How the firm is doing: Executive Summary, P&L Report, Partner Financials, Clients and Revenue Forecast." | the views exist | FinancialsWindow.xaml:387-434 |
| overview | 19 | TRUE | "Whether a job is on budget, and where its budget comes from: Overview, and Budget assumptions." | right | FinancialsWindow.xaml:245-343,1169 |
| overview | 21 | PARTLY | "How each person is graded: Performance Summary, inside Analytics & Insights." | right | FilterBar.cs:25-34 |
| overview | 23 | TRUE | "What a number means: Tools, KPI Dictionary." | right | FinancialsWindow.xaml:162-170 |
| overview | 27 | TRUE | "title": "The numbers" | heading | - |
| overview | 37 | PARTLY | "say": "Start with which projects: the hot list, or every active job." | right | FinancialsService.cs:636-641 |
| overview | 43 | PARTLY | "say": "These views show the firm: revenue, billings, AR, partners, clients, and the forecast." | revenue is on the P&L Report | FinancialsWindow.xaml:387-434; GlProfitLossView.xaml:212 |
| overview | 49 | PARTLY | "say": "Overview shows every job's fee, hours and billing. Budget assumptions shows how its hours budget is set." | right | FinancialsWindow.xaml:245-343,387-392 |
| overview | 77 | PARTLY | "say": "And if a number is unclear, the KPI Dictionary says what it is and how it is worked out." | right | FinancialMetricDictionaryWindow.xaml.cs:69-88 |

## Lines that rest on a rule still waiting for Ian's yes

No line states any of the three rules, so none becomes false if he refuses. These lines describe or point at figures that would move.

1. Jobs with labour before 2019 left out of dollars per hour (AnalyticsModels.cs:188,219; EmployeePerformanceService.cs:107): analytics 14, 17, 34, 103; overview 20; grades 26, 85. The measured test results behind grades 37, 38, 91 would have to be measured again.
2. Estimating ranked by percent missed (PerformanceScoring.cs, ScorePmDmGroups): no words. It moves the scores on screen at analytics 109 and 115 (note 25).
3. The same jobs left out of estimating and delivery (PmPerformanceService.cs:24-26,41; HistoricalAnalyticsViewModel.cs, budget accuracy loop): analytics 35, 103, and the scores on screen at 109 and 115.

Grades 39 (new words) mentions the separate PM and DM grade, but not how it is made.

## 22 Dec 2026, closing pass for board row 10464: the six scripts read again at 9500eb41

The section above was written at 86c73dc1. Since then 9500eb41 was pushed (the grading rules, the rate rule, the looks and
the review fixes), and the row's done-when asks for the scripts "corrected to the fixed code". This pass read them again.

Where the six scripts are (they are not in the repo): `C:\Users\ilalonde\Documents\KOR Demo Videos\`
financials-overview.json (77 lines), financials-firm.json (129), financials-budgets.json (97), financials-analytics.json (144),
financials-grades.json (120), financials-staff-collections.json (86): 653 lines. Copies as they were before this pass:
the lead's scratchpad, `howto-before-2` (the copies from before the 86c73dc1 pass are in the earlier scratchpad, `howto-before`).

Lines read 653 of 653 against the code at 9500eb41 (`git diff 86c73dc1 9500eb41` of the windows and texts each script rests
on, then every name a step clicks or points at searched in the XAML at 9500eb41, and every sentence of the notes held against
the constant, tooltip or query it describes). Changed: 10 lines (6 comment lines that say where the words were read, 4 note
lines). No spoken line ("say") and no step target changed.

| Script | Line | Before | After | Code at 9500eb41 |
|---|---|---|---|---|
| analytics | 34 | "Project fee per hour: low, typical and high across the jobs shown with 50 hours or more. It is a job's total fee, billed or not yet, per hour of engineering and drafting; typical is the middle job." | the same, then: "A job with labour before 1 January 2019 is left out, because its hours from before that date are not in Deltek." | AnalyticsModels.cs:213 (RateRule), :219 (FeePerHr is 0 for such a job); HistoricalAnalyticsViewModel.cs:946, :966 |
| analytics | 35 | "Budget estimate accuracy: how often a finished job took between half and one and a half times the hours estimated. Typical error is how far the middle job's hours were from its estimate." | the same, then: "A job with labour before 1 January 2019 is left out here too." | AnalyticsModels.cs:190 (HoursIncompleteRule names the Budget Accuracy card); HistoricalAnalyticsHelpWindow.xaml (the accuracy note says the same) |
| grades | 26 | "... What a job bills per hour is taken over its whole life." | the same, then: "A job with labour before 1 January 2019 is left out of that second part, because its hours from before that date are not in Deltek; it still counts in billable time." | EmployeePerformanceService.cs:39 (PeriodRule ends with HoursIncompleteRule), :92-108 |
| budgets | 24 | "An hours budget is set one of two ways: from the job's fee, before any overage, divided by the target fee per hour, or from how long similar past jobs took. A budget entered in Deltek is not read." | "An hours budget is set one of two ways: from the job's fee divided by the target fee per hour, or from how long similar past jobs took. The fee here is the fixed fee plus the work billed by the hour, without anything billed past those two. A budget entered in Deltek is not read." | FinancialsService.cs FeeBasis (new since 86c73dc1; the panel under "How are hours budgets set?" in FinancialsWindow.xaml now says this sentence) |
| overview 5, firm 6, budgets 7, analytics 7, grades 9, staff 4 | comment | "... re-read against the code at 86c73dc1, 22 Dec 2026." | "... at 86c73dc1, and again at 9500eb41, 22 Dec 2026." | the six comment lines that say which code the words were read from |

Why the three lines about jobs with labour before 2019 change now: the section above kept that rule out of the scripts
because it was still waiting for Ian's yes. He has since said yes to it (docs/HANDOVER.md, "Ian today, do not re-ask: yes
to the three grading rules"), and the windows at 9500eb41 state it in their own tooltips, so a line that says "the jobs
shown with 50 hours or more" with no exception was no longer true. The list "Lines that rest on a rule still waiting for
Ian's yes" above is therefore history, not a list of things still waiting.

Read and left as they are, because the code at 9500eb41 still says so (what was looked at, not a full list of the 643 lines):
- firm 26 and 81 ("Executive Summary: cash, billings, AR, net income and delivery"): the card's own line under its name
  changed from "Revenue, billings, AR and delivery" to "Billings, AR and delivery" (FinancialsWindow.xaml:400), and the
  screen still has the tiles Cash Position, Billings To Date, AR Outstanding and Net Income (T12mo)
  (ExecutiveSummaryService.cs:314, :405, :592, :696). The script never said "revenue" of this view.
- firm 30 and 105 (the forecast and the backlog), firm 31 and 122 (the dictionary's search): FinancialsWindow.xaml:424-430,
  FinancialMetricDictionaryWindow.xaml:41.
- budgets 25 to 29 and the six steps: FinancialsWindow.xaml:247 to 325 and :1169-1170 (Budget Src; "Budgets entered in Deltek
  are not read").
- analytics 24 to 27, 33 and every step target: HistoricalAnalyticsViewModel.FilterBar.cs:27-33, :46, :72, :76;
  HistoricalAnalyticsWindow.xaml:101, :171, :182, :209, :221, :305, :338, :415.
- grades 25 to 31, 37 to 40, 46, 47: PerformanceScoring.cs:90-94 (0.40, 0.60, 75), EmployeePerformanceService.cs:36, :40
  (24 months, 500 hours), GradeTrust.cs:22-45, HistoricalAnalyticsViewModel.cs:191-214 and :739, HistoricalAnalyticsWindow.xaml:375,
  :391, :742, :1143. PerformanceScoring.cs, EmployeePerformanceService.cs, EmployeeSummaryRow.cs and GradeTrust.cs do not
  differ between 86c73dc1 and 9500eb41 (`git diff --stat`: no lines); the view model and the window do, and their changed
  texts were read (the no-rate rule, the tooltips).
- staff 24 to 28 and every step target: StaffUtilizationPeriod.cs:58, :61, :65 (7 dates, 28 dates, 12 weeks),
  StaffUtilizationWindow.xaml.cs:352, :423-424 (85 / 65, 90 / 60), StaffUtilizationWindow.xaml:126, :148, :157, :266, :313, :403.
  `git diff --stat 86c73dc1 9500eb41` of the Staff Utilization window, its period and its definitions: no change.

The US dollar rate branch (fin-r17-fx, 38da30bf): 0 of the 653 lines are true only there, so nothing is held back for its
release. How that was checked is in the lead's scratchpad, `howto-fx-lines.md`: no script line speaks of a dollar rate, a
currency or a conversion (0 hits in 6 of 6 files), and the branch renames or removes no control a script names.

The maker's own offline check (`make-demo.ps1 <script> --check`, App Demo Maker) after the edits, 22 Dec 18:21 to 18:22:
6 of 6 exit 0, each "It reads correctly"; the budgets script's action fingerprint is the one it had before (32BEE5B37DF1),
as no step was touched.

Not done in this pass: nothing was filmed and the app was not opened. The "NOT PROVEN on the real app" lines at the top of
each script stand as they were.
