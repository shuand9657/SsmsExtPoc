using System;
using System.ComponentModel.Design;
using System.Runtime.InteropServices;
using System.Threading;
using EnvDTE80;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using SsmsExtPoc.Commands;
using SsmsExtPoc.Completion;
using SsmsExtPoc.Diagnostics;
using SsmsExtPoc.Settings;
using SsmsExtPoc.Editor;
using SsmsExtPoc.ObjectExplorer;
using Task = System.Threading.Tasks.Task;

namespace SsmsExtPoc
{
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [InstalledProductRegistration("#110", "#112", "0.1")]
    [ProvideMenuResource("Menus.ctmenu", 1)]
    [ProvideAutoLoad(VSConstants.UICONTEXT.ShellInitialized_string, PackageAutoLoadFlags.BackgroundLoad)]
    [Guid(PackageGuids.PackageString)]
    public sealed class SsmsExtPocPackage : AsyncPackage
    {
        internal DTE2 Dte { get; private set; }

        private TextViewHooker _textViewHooker;
        private ObjectExplorerExtender _objectExplorer;
        private EnvDTE.WindowEvents _windowEvents;
        private EnvDTE.DTEEvents _dteEvents;
        private UiStallMonitor _stallMonitor;

        protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

            Log.Initialize(this);
            Log.Write("Package initializing...");
            _stallMonitor = new UiStallMonitor();

            Dte = (DTE2)await GetServiceAsync(typeof(EnvDTE.DTE));
            var commandService = (OleMenuCommandService)await GetServiceAsync(typeof(IMenuCommandService));

            PocSettings.Initialize(this);
            ApplyNativeIntelliSense();

            _textViewHooker = new TextViewHooker(this);
            _objectExplorer = new ObjectExplorerExtender();

            ShowConnectionCommand.Register(this, commandService);
            FormatSqlCommand.Register(this, commandService);
            CompletionSpikeCommand.Register(this, commandService);
            CompletionCommands.Register(this, commandService, _textViewHooker);

            _windowEvents = Dte.Events.WindowEvents;
            _windowEvents.WindowActivated += OnWindowActivated;
            _dteEvents = Dte.Events.DTEEvents;
            _dteEvents.OnBeginShutdown += OnBeginShutdown;

            _textViewHooker.Start();
            _objectExplorer.TryAttach();

            Log.Write("Package initialized.");
        }

        private void ApplyNativeIntelliSense()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                NativeIntelliSense.Apply((EnvDTE.DTE)Dte, PocSettings.CompletionEnabled);
            }
            catch (Exception ex)
            {
                Log.Write("Apply native IntelliSense setting failed: " + ex);
            }
        }

        private void OnBeginShutdown()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                NativeIntelliSense.Restore((EnvDTE.DTE)Dte);
            }
            catch (Exception ex)
            {
                Log.Write("Restore native IntelliSense failed: " + ex);
            }
        }

        private void OnWindowActivated(EnvDTE.Window gotFocus, EnvDTE.Window lostFocus)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                _objectExplorer.TryAttach();
            }
            catch (Exception ex)
            {
                Log.Write("WindowActivated error: " + ex);
            }
        }
    }
}
