import 'dart:async';

import 'package:material_ui/material_ui.dart';

import 'api/auth_api.dart';

class HomePage extends StatefulWidget {
  final UserSession session;
  final VoidCallback onLogout;

  const HomePage({super.key, required this.session, required this.onLogout});

  @override
  State<HomePage> createState() => _HomePageState();
}

class _HomePageState extends State<HomePage> {
  Timer? expiryTimer;
  bool ended = false;

  @override
  void initState() {
    super.initState();

    final remaining = widget.session.expiresAt.difference(DateTime.now());

    expiryTimer = Timer(
      remaining.isNegative ? Duration.zero : remaining,
      endSession,
    );
  }

  void endSession() {
    if (!mounted || ended) return;

    ended = true;
    expiryTimer?.cancel();
    widget.onLogout();
  }

  @override
  void dispose() {
    expiryTimer?.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    const green = Color(0xFF174B3E);
    const paper = Color(0xFFF7F5ED);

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
            key: const ValueKey('logout'),
            tooltip: '\u00c7\u0131k\u0131\u015f yap',
            onPressed: endSession,
            icon: const Icon(Icons.logout, color: green),
          ),
        ],
      ),
      body: SafeArea(
        child: ListView(
          padding: const EdgeInsets.all(20),
          children: [
            const Text(
              'KAMP\u00dcS KAYIP E\u015eYA PORTALI',
              style: TextStyle(
                color: green,
                fontWeight: FontWeight.bold,
                letterSpacing: 1,
              ),
            ),
            const SizedBox(height: 20),
            Text(
              'Ho\u015f geldin, ${widget.session.profile.displayName}',
              style: const TextStyle(
                color: green,
                fontFamily: 'serif',
                fontSize: 30,
              ),
            ),
            const SizedBox(height: 16),
            Text(
              widget.session.profile.isStudent
                  ? '\u00d6\u011frenci hesab\u0131'
                  : 'Kullan\u0131c\u0131 hesab\u0131',
              style: const TextStyle(color: green),
            ),
            const SizedBox(height: 24),
            const Divider(),
            const SizedBox(height: 20),
            const Text(
              'Oturum a\u00e7\u0131k',
              style: TextStyle(
                color: green,
                fontSize: 20,
                fontWeight: FontWeight.bold,
              ),
            ),
            const SizedBox(height: 8),
            const Text('Kimlik do\u011frulamas\u0131 ba\u015far\u0131l\u0131.'),
            const SizedBox(height: 24),
            Image.asset(
              'assets/branding/campus_illustration.png',
              fit: BoxFit.contain,
            ),
            const SizedBox(height: 24),
            const Text(
              '\u0130lanlar sonraki geli\u015ftirme ad\u0131m\u0131nda eklenecek.',
            ),
          ],
        ),
      ),
    );
  }
}
