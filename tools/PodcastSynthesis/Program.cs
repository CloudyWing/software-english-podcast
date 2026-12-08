using PodcastSynthesis.Cli;

return await new CommandRunner().RunAsync(args, Console.Out, Console.Error, CancellationToken.None).ConfigureAwait(false);
