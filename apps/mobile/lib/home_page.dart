import 'dart:async';

import 'package:material_ui/material_ui.dart';

import 'api/auth_api.dart';
import 'api/reports_api.dart';

class HomePage extends StatefulWidget {
  final UserSession session;
  final VoidCallback onLogout;
  final Future<List<MobileReport>> Function()? loadReports;

  const HomePage({
    super.key,
    required this.session,
    required this.onLogout,
    this.loadReports,
  });

  @override
  State<HomePage> createState() => _HomePageState();
}

class _HomePageState extends State<HomePage> with WidgetsBindingObserver {
  static const green = Color(0xFF174B3E);
  static const paper = Color(0xFFF7F5ED);
  static const muted = Color(0xFF52665D);

  Timer? expiryTimer;

  bool ended = false;
  bool loading = false;
  bool failed = false;
  bool loaded = false;

  int page = 0;

  List<MobileReport> reports = [];

  @override
  void initState() {
    super.initState();

    WidgetsBinding.instance.addObserver(this);

    final remaining = widget.session.expiresAt.difference(DateTime.now());

    expiryTimer = Timer(
      remaining.isNegative ? Duration.zero : remaining,
      endSession,
    );

    refresh();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed &&
        !widget.session.expiresAt.isAfter(DateTime.now())) {
      endSession();
    }
  }

  void endSession() {
    if (!mounted || ended) return;

    ended = true;
    expiryTimer?.cancel();

    widget.onLogout();
  }

  Future<void> refresh() async {
    if (loading || ended) return;

    if (!widget.session.expiresAt.isAfter(DateTime.now())) {
      endSession();
      return;
    }

    setState(() {
      loading = true;
      failed = false;
    });

    try {
      final result =
          await (widget.loadReports?.call() ??
              ReportsApi().mine(widget.session));

      if (!mounted || ended) return;

      if (!widget.session.expiresAt.isAfter(DateTime.now())) {
        endSession();
        return;
      }

      setState(() {
        reports = result;
        loaded = true;
      });
    } on ReportsException catch (error) {
      if (!mounted || ended) return;

      if (error.unauthorized) {
        endSession();
        return;
      }

      setState(() => failed = true);
    } catch (_) {
      if (mounted && !ended) {
        setState(() => failed = true);
      }
    } finally {
      if (mounted && !ended) {
        setState(() => loading = false);
      }
    }
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    expiryTimer?.cancel();
    super.dispose();
  }

  Widget counter(String label, String value) {
    return Card(
      color: const Color(0xFFFFFDF8),
      elevation: 0,
      child: Padding(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              value,
              style: const TextStyle(
                color: green,
                fontSize: 30,
                fontWeight: FontWeight.bold,
              ),
            ),
            Text(label, style: const TextStyle(color: muted)),
          ],
        ),
      ),
    );
  }

  Widget reportCard(MobileReport report) {
    final lost = report.reportType == 'Lost';

    final status = switch (report.status) {
      'Active' => 'Aktif',
      'Resolved' => '\u00c7\u00f6z\u00fcld\u00fc',
      'Cancelled' => '\u0130ptal edildi',
      _ => report.status,
    };

    return Card(
      elevation: 0,
      color: const Color(0xFFFFFDF8),
      child: ExpansionTile(
        key: ValueKey(report.id),
        leading: Icon(
          Icons.inventory_2_outlined,
          color: lost ? const Color(0xFFAA3B2B) : green,
        ),
        title: Text(
          report.title,
          style: const TextStyle(color: green, fontWeight: FontWeight.bold),
        ),
        subtitle: Text(
          '${lost ? "Kay\u0131p" : "Bulunan"}'
          ' \u2022 $status'
          '${report.isHidden ? " \u2022 Gizli" : ""}\n'
          '${report.category} \u2022 ${report.locationText}',
        ),
        childrenPadding: const EdgeInsets.all(16),
        expandedCrossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(report.description),
          Text('Renk: ${report.color ?? "-"}'),
          Text('Marka: ${report.brand ?? "-"}'),
        ],
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final active = reports.where((report) => report.status == 'Active').length;

    final available = loaded && !failed;

    return Scaffold(
      backgroundColor: paper,
      appBar: AppBar(
        backgroundColor: paper,
        automaticallyImplyLeading: false,
        title: const Text(
          'Kay\u0131p E\u015fya',
          style: TextStyle(color: green, fontWeight: FontWeight.bold),
        ),
        actions: [
          IconButton(
            tooltip: 'Yenile',
            onPressed: loading ? null : refresh,
            icon: const Icon(Icons.refresh, color: green),
          ),
          IconButton(
            key: const ValueKey('logout'),
            tooltip: '\u00c7\u0131k\u0131\u015f yap',
            onPressed: endSession,
            icon: const Icon(Icons.logout, color: green),
          ),
        ],
      ),
      body: SafeArea(
        child: RefreshIndicator(
          onRefresh: refresh,
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.all(20),
            children: [
              const Text(
                'KULLANICI \u0130\u015eLEMLER\u0130',
                style: TextStyle(
                  color: green,
                  letterSpacing: 1,
                  fontWeight: FontWeight.bold,
                ),
              ),
              const SizedBox(height: 12),
              const Text(
                '\u0130lan ve e\u015fle\u015ftirme merkezi',
                style: TextStyle(
                  fontSize: 32,
                  fontFamily: 'serif',
                  color: green,
                ),
              ),
              const SizedBox(height: 12),
              Text(
                'Ho\u015f geldin, ${widget.session.profile.displayName}',
                style: const TextStyle(color: muted),
              ),
              const SizedBox(height: 20),
              Wrap(
                spacing: 8,
                children: [
                  ChoiceChip(
                    label: const Text('Genel bak\u0131\u015f'),
                    selected: page == 0,
                    onSelected: (_) => setState(() => page = 0),
                  ),
                  ChoiceChip(
                    label: const Text('\u0130lanlar\u0131m'),
                    selected: page == 1,
                    onSelected: (_) => setState(() => page = 1),
                  ),
                ],
              ),
              const SizedBox(height: 20),
              if (loading) const LinearProgressIndicator(),
              if (failed) ...[
                const Text(
                  '\u0130lanlar al\u0131namad\u0131.',
                  style: TextStyle(color: Colors.red),
                ),
                OutlinedButton(
                  onPressed: refresh,
                  child: const Text('Tekrar dene'),
                ),
              ],
              if (page == 0) ...[
                counter('Aktif ilanlar', available ? '$active' : '\u2014'),
                counter(
                  'Toplam listelenen ilan',
                  available ? '${reports.length}' : '\u2014',
                ),
                const SizedBox(height: 12),
                OutlinedButton.icon(
                  onPressed: () => setState(() => page = 1),
                  icon: const Icon(Icons.list_alt),
                  label: const Text('\u0130lanlar\u0131m\u0131 g\u00f6r'),
                ),
                const SizedBox(height: 20),
                Image.asset('assets/branding/campus_illustration.png'),
              ],
              if (page == 1 && available) ...[
                const Text(
                  '\u0130lanlar\u0131m',
                  style: TextStyle(
                    color: green,
                    fontSize: 24,
                    fontWeight: FontWeight.bold,
                  ),
                ),
                if (reports.isEmpty)
                  const Padding(
                    padding: EdgeInsets.symmetric(vertical: 24),
                    child: Text('Hen\u00fcz ilan\u0131n\u0131z bulunmuyor.'),
                  ),
                ...reports.map(reportCard),
                if (reports.length == 100)
                  const Text('Son 100 ilan g\u00f6steriliyor.'),
              ],
              const SizedBox(height: 24),
              const Divider(),
              const Text(
                'Hassas ki\u015fisel bilgileri ilanlarda '
                'payla\u015fmay\u0131n.',
                textAlign: TextAlign.center,
                style: TextStyle(color: muted),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
