using Servy.Core.DTOs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Servy.Core.Validation
{
    /// <summary>
    /// Shared reflection helper for discovering and evaluating <see cref="ServicePathAttribute"/> properties across DTOs and options objects.
    /// </summary>
    public static class ServicePathValidator
    {
        /// <summary>
        /// Evaluates all properties decorated with <see cref="ServicePathAttribute"/> on <paramref name="target"/>
        /// and returns the first violation encountered, or <c>null</c> if all paths pass.
        /// </summary>
        /// <typeparam name="T">The type containing path properties to validate.</typeparam>
        /// <param name="target">The instance whose path properties should be inspected.</param>
        /// <param name="validatePath">Delegate invoked as <c>validatePath(path, isFile)</c>, returning whether the path
        /// exists and is valid. <c>isFile</c> is <c>true</c> to validate the path as a file and <c>false</c> to validate
        /// it as a directory; it is taken from <see cref="ServicePathAttribute.IsFile"/>.</param>
        /// <returns>A <see cref="ServicePathViolation"/> detailing the failure, or <c>null</c> if valid.</returns>
        /// <exception cref="InvalidOperationException">Thrown when a property decorated with <see cref="ServicePathAttribute"/> is not a <see cref="string"/>.</exception>
        public static ServicePathViolation FindFirstViolation<T>(T target, Func<string, bool, bool> validatePath)
          => FindAllViolations(target, validatePath).FirstOrDefault();

        /// <summary>
        /// Evaluates all properties decorated with <see cref="ServicePathAttribute"/> on <paramref name="target"/>
        /// and returns all violations encountered.
        /// </summary>
        /// <typeparam name="T">The type containing path properties to validate.</typeparam>
        /// <param name="target">The instance whose path properties should be inspected.</param>
        /// <param name="validatePath">Delegate invoked as <c>validatePath(path, isFile)</c>, returning whether the path
        /// exists and is valid. <c>isFile</c> is <c>true</c> to validate the path as a file and <c>false</c> to validate
        /// it as a directory; it is taken from <see cref="ServicePathAttribute.IsFile"/>.</param>
        /// <returns>A collection of <see cref="ServicePathViolation"/> detailing all failures.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown, when the returned sequence is enumerated rather than when this method is called, if a property decorated with
        /// <see cref="ServicePathAttribute"/> is not a <see cref="string"/>.
        /// </exception>
        public static IEnumerable<ServicePathViolation> FindAllViolations<T>(T target, Func<string, bool, bool> validatePath)
        {
            if (target == null) yield break;

            foreach (var property in target.GetType().GetProperties().OrderBy(p => p.MetadataToken))
            {
                var attr = property.GetCustomAttribute<ServicePathAttribute>();
                if (attr == null) continue;

                if (property.PropertyType != typeof(string))
                    throw new InvalidOperationException(
                        $"[ServicePath] is only valid on string properties; {property.DeclaringType?.Name}.{property.Name} is {property.PropertyType.Name}.");
                var value = (string)property.GetValue(target);
                bool isEmpty = string.IsNullOrWhiteSpace(value);

                // 1. Mandatory presence check
                if (attr.Required && isEmpty)
                {
                    yield return new ServicePathViolation(property, attr, value, isMissing: true);
                }

                // 2. File/Directory existence and syntax validity check
                if (!isEmpty && !validatePath(value, attr.IsFile))
                {
                    yield return new ServicePathViolation(property, attr, value, isMissing: false);
                }
            }
        }

        /// <summary>
        /// Lists the paths decorated with <see cref="ServicePathAttribute"/> that are set on <paramref name="target"/>
        /// but fail <paramref name="validatePath"/>, in declaration order. This is what an import with the
        /// skip-path-validation option reports: the paths it keeps although they do not exist on this machine.
        /// </summary>
        /// <typeparam name="T">The type containing path properties to inspect.</typeparam>
        /// <param name="target">The instance whose path properties should be inspected.</param>
        /// <param name="validatePath">Delegate invoked as <c>validatePath(path, isFile)</c>, as for
        /// <see cref="FindAllViolations{T}(T, Func{string, bool, bool})"/>.</param>
        /// <returns>
        /// The violations whose <see cref="ServicePathViolation.IsMissing"/> is <c>false</c>; an empty list when every
        /// configured path passes. An empty required path is not listed: it is an error even when paths are not checked.
        /// </returns>
        /// <exception cref="InvalidOperationException">Thrown when a property decorated with <see cref="ServicePathAttribute"/> is not a <see cref="string"/>.</exception>
        public static IReadOnlyList<ServicePathViolation> FindNonExistentPaths<T>(T target, Func<string, bool, bool> validatePath)
            => FindAllViolations(target, validatePath).Where(v => !v.IsMissing).ToList();

        /// <summary>
        /// Formats violations as one line per path, <c>- &lt;label&gt;: &lt;value&gt;</c>, for a warning or a confirmation prompt.
        /// </summary>
        /// <param name="violations">The violations to list, typically from <see cref="FindNonExistentPaths{T}(T, Func{string, bool, bool})"/>.</param>
        /// <returns>The lines joined with <see cref="Environment.NewLine"/>; an empty string for no violations.</returns>
        public static string FormatPathList(IEnumerable<ServicePathViolation> violations)
            => string.Join(Environment.NewLine, violations.Select(v => $"- {v.Attribute.Label}: {v.Value}"));
    }
}
