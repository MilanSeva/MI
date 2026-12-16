using MahantInv.Web.Infrastructure.Interfaces;
using MahantInv.Web.Infrastructure.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace MahantInv.Web.Service
{
    /// <summary>
    /// Sends emails in the background, one at a time, so a request never waits for the mail server.
    /// The queue is in memory: emails still waiting are sent while the app shuts down, but lost if it crashes.
    /// </summary>
    public class EmailQueue : BackgroundService
    {
        private readonly Channel<Email> _emails = Channel.CreateUnbounded<Email>();
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<EmailQueue> _logger;

        public EmailQueue(IServiceScopeFactory scopeFactory, ILogger<EmailQueue> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        public void Enqueue(Email email)
        {
            if (!_emails.Writer.TryWrite(email))
            {
                _logger.LogWarning("Email \"{Subject}\" not sent: the app is shutting down", email.Subject);
            }
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // Ends when StopAsync completes the queue, after the emails already in it are sent
            await foreach (var email in _emails.Reader.ReadAllAsync(CancellationToken.None))
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<IEmailService>().SendEmailAsync(email);
                }
                catch (Exception e)
                {
                    _logger.LogError(e, "Email \"{Subject}\" could not be sent", email.Subject);
                }
            }
        }

        public override Task StopAsync(CancellationToken cancellationToken)
        {
            _emails.Writer.TryComplete();
            return base.StopAsync(cancellationToken);
        }
    }
}
